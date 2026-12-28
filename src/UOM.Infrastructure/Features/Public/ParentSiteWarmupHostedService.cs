using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace UOM.Infrastructure.Features.Public;

// Uygulama açılınca ana site haberlerini, dergi ve videolarını ziyaretçi gelmeden çeker.
// Konteyner yeni açıldığında DNS birkaç saniye hazır olmayabiliyor; o yüzden başarısız olursa
// artan aralıklarla yeniden dener. Başarılı olunca durur; sonrasını ParentSiteFeed'in önbelleği yönetir.
public sealed class ParentSiteWarmupHostedService(
    ParentSiteFeed feed,
    IOptions<ParentSiteOptions> options,
    ILogger<ParentSiteWarmupHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5),
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        for (var attempt = 0; attempt < Delays.Length; attempt++)
        {
            try
            {
                await Task.Delay(Delays[attempt], stoppingToken);
                if (await feed.WarmAsync(stoppingToken))
                {
                    logger.LogInformation("Ana site içeriği açılışta alındı ({Attempt}. deneme).", attempt + 1);
                    return;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Ana site açılış denemesi başarısız ({Attempt}. deneme).", attempt + 1);
            }
        }

        logger.LogWarning("Ana site içeriği açılışta alınamadı; ziyaretlerde yeniden denenecek.");
    }
}
