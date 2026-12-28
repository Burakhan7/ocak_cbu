using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UOM.Application.Features.Public;

namespace UOM.Infrastructure.Features.Public;

public sealed class ParentSiteFeed(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IOptions<ParentSiteOptions> options,
    ILogger<ParentSiteFeed> logger) : IParentSiteFeed
{
    public const string HttpClientName = "ParentSite";
    public const string CacheKey = "parent-site-feed:v2";
    public const string HubCacheKey = "parent-site-hub-extras:v1";
    private const int MaxDetailImageLookups = 4;

    private static readonly string[] RssPaths = ["/feed", "/rss"];

    // Başarısız bir denemeden sonra bu kadar beklenir (o sürede sayfalar her istekte ana siteyi beklemesin).
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(2);

    // Son başarılı sonuçlar: ana site bir an yanıt vermezse ana sayfa boş kalmasın, bunlar gösterilsin.
    private volatile ParentSiteSnapshot? lastFeed;
    private volatile ParentSiteHubExtras? lastHub;

    public async Task<ParentSiteSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        var current = options.Value;
        if (!current.Enabled)
        {
            return ParentSiteSnapshot.Empty;
        }

        if (cache.TryGetValue(CacheKey, out ParentSiteSnapshot? cached) && cached is not null)
        {
            return cached;
        }

        return await LoadFeedAsync(current, cancellationToken);
    }

    public async Task<ParentSiteHubExtras> GetHubExtrasAsync(CancellationToken cancellationToken = default)
    {
        var current = options.Value;
        if (!current.Enabled)
        {
            return ParentSiteHubExtras.Empty;
        }

        if (cache.TryGetValue(HubCacheKey, out ParentSiteHubExtras? cached) && cached is not null)
        {
            return cached;
        }

        return await LoadHubAsync(current, cancellationToken);
    }

    // Açılışta arka planda çağrılır (ParentSiteWarmupHostedService): önbelleğe bakmadan, henüz hiç başarılı
    // sonuç alınamamış kısmı yeniden çeker. İkisi de en az bir kez alındıysa true döner.
    public async Task<bool> WarmAsync(CancellationToken cancellationToken = default)
    {
        var current = options.Value;
        if (!current.Enabled)
        {
            return true;
        }

        if (lastFeed is null)
        {
            await LoadFeedAsync(current, cancellationToken);
        }

        if (lastHub is null)
        {
            await LoadHubAsync(current, cancellationToken);
        }

        return lastFeed is not null && lastHub is not null;
    }

    private async Task<ParentSiteSnapshot> LoadFeedAsync(ParentSiteOptions current, CancellationToken cancellationToken)
    {
        var loaded = await FetchAsync(current, cancellationToken);
        if (loaded.Items.Count > 0)
        {
            lastFeed = loaded;
            cache.Set(CacheKey, loaded, FreshFor(current));
            return loaded;
        }

        var previous = lastFeed;
        if (previous is not null)
        {
            logger.LogWarning("Ana site şu an yanıt vermiyor; son alınan haberler gösteriliyor.");
        }

        var shown = previous ?? loaded;
        cache.Set(CacheKey, shown, RetryAfterFailure);
        return shown;
    }

    private async Task<ParentSiteHubExtras> LoadHubAsync(ParentSiteOptions current, CancellationToken cancellationToken)
    {
        var loaded = await FetchHubAsync(current, cancellationToken);
        if (loaded.Magazines.Count + loaded.Videos.Count > 0)
        {
            lastHub = loaded;
            cache.Set(HubCacheKey, loaded, FreshFor(current));
            return loaded;
        }

        var previous = lastHub;
        if (previous is not null)
        {
            logger.LogWarning("Ana site şu an yanıt vermiyor; son alınan dergi ve videolar gösteriliyor.");
        }

        var shown = previous ?? loaded;
        cache.Set(HubCacheKey, shown, RetryAfterFailure);
        return shown;
    }

    private static TimeSpan FreshFor(ParentSiteOptions current) =>
        TimeSpan.FromMinutes(Math.Clamp(current.CacheMinutes <= 0 ? 30 : current.CacheMinutes, 5, 180));

    private async Task<ParentSiteSnapshot> FetchAsync(ParentSiteOptions current, CancellationToken cancellationToken)
    {
        var origins = (current.Origins is { Length: > 0 } ? current.Origins : ParentSiteOptions.DefaultOrigins)
            .Where(ParentSiteText.IsHttp)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToArray();

        if (origins.Length == 0)
        {
            return ParentSiteSnapshot.Empty;
        }

        var probes = await Task.WhenAll(origins.Select(origin => ProbeAsync(origin, cancellationToken)));
        var snapshot = ParentSiteFeedSelector.Choose(probes);
        if (snapshot.Items.Count == 0)
        {
            logger.LogWarning("Ana site haberleri alınamadı. Yerel içerik gösterilecek.");
        }
        else
        {
            logger.LogInformation("Ana site kaynağı kullanıldı: {Source}", snapshot.SourceUrl);
        }

        return snapshot;
    }

    private async Task<ParentSiteHubExtras> FetchHubAsync(ParentSiteOptions current, CancellationToken cancellationToken)
    {
        var origins = (current.Origins is { Length: > 0 } ? current.Origins : ParentSiteOptions.DefaultOrigins)
            .Where(ParentSiteText.IsHttp)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToArray();

        if (origins.Length == 0)
        {
            return ParentSiteHubExtras.Empty;
        }

        var probes = await Task.WhenAll(origins.Select(origin => ProbeHubAsync(origin, cancellationToken)));
        var extras = ParentSiteFeedSelector.ChooseHub(probes);
        if (extras.Magazines.Count == 0 && extras.Videos.Count == 0)
        {
            logger.LogWarning("Ana site dergi ve video listesi alınamadı.");
        }
        else
        {
            logger.LogInformation(
                "Ana site dergi/video kaynağı kullanıldı: {Magazines} dergi, {Videos} video.",
                extras.Magazines.Count,
                extras.Videos.Count);
        }

        return extras;
    }

    private async Task<HubOriginProbe> ProbeHubAsync(string origin, CancellationToken cancellationToken)
    {
        var root = origin.TrimEnd('/');
        var host = HostOf(root);
        var magazineUrl = root + "/dergi_sayilar?page=1";
        var videoUrl = root + "/video_galeri";
        try
        {
            var magazineBody = await ReadHubPageAsync(magazineUrl, host, cancellationToken);
            var videoBody = await ReadHubPageAsync(videoUrl, host, cancellationToken);
            var magazines = ParentSiteListingParser.ParseMagazineFeed(magazineBody, magazineUrl);
            var videos = ParentSiteListingParser.ParseVideoGalleryHtml(videoBody);
            var gallery = videos.Count > 0 && videoUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? videoUrl
                : null;
            return new HubOriginProbe(root, magazines, videos, gallery);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ana site dergi veya video listesi alınamadı: {Origin}", root);
            return new HubOriginProbe(root, [], [], null);
        }
    }

    private async Task<string?> ReadHubPageAsync(string url, string expectedHost, CancellationToken cancellationToken)
    {
        try
        {
            return await GetStringAsync(url, expectedHost, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Ana site sayfası okunamadı.");
            return null;
        }
    }

    private async Task<OriginProbe> ProbeAsync(string origin, CancellationToken cancellationToken)
    {
        var root = origin.TrimEnd('/');
        try
        {
            foreach (var path in RssPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var url = root + path;
                var body = await GetStringAsync(url, HostOf(root), cancellationToken);
                var items = ParentSiteListingParser.ParseFeedXml(body, url);
                if (items.Count > 0)
                {
                    var withImages = await FillMissingImagesAsync(items, HostOf(root), cancellationToken);
                    return new OriginProbe(root, withImages, url, [], null);
                }
            }

            var listingUrl = root + "/blog";
            var listing = await GetStringAsync(listingUrl, HostOf(root), cancellationToken);
            var htmlItems = ParentSiteListingParser.ParseListingHtml(listing, listingUrl);
            if (htmlItems.Count > 0)
            {
                htmlItems = await FillMissingImagesAsync(htmlItems, HostOf(root), cancellationToken);
            }

            return new OriginProbe(root, [], null, htmlItems, htmlItems.Count > 0 ? listingUrl : null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ana site yanıt vermedi: {Origin}", root);
            return new OriginProbe(root, [], null, [], null);
        }
    }

    private async Task<IReadOnlyList<ParentSiteItem>> FillMissingImagesAsync(
        IReadOnlyList<ParentSiteItem> items,
        string expectedHost,
        CancellationToken cancellationToken)
    {
        var pending = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(items[i].ImageUrl)
                && items[i].Kind == ParentSiteItemKind.Event
                && IsSameHost(items[i].ExternalUrl, expectedHost))
            {
                pending.Add(i);
            }
        }

        for (var i = 0; i < items.Count && pending.Count < MaxDetailImageLookups; i++)
        {
            if (string.IsNullOrWhiteSpace(items[i].ImageUrl)
                && items[i].Kind != ParentSiteItemKind.Event
                && IsSameHost(items[i].ExternalUrl, expectedHost))
            {
                pending.Add(i);
            }
        }

        if (pending.Count == 0)
        {
            return items;
        }

        var images = new Dictionary<int, string>();
        foreach (var index in pending.Take(MaxDetailImageLookups))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var html = await GetStringAsync(items[index].ExternalUrl, expectedHost, cancellationToken);
                var image = ParentSiteListingParser.ParseDetailImage(html, items[index].ExternalUrl);
                if (!string.IsNullOrWhiteSpace(image))
                {
                    images[index] = image;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Ana site kapak görseli okunamadı.");
            }
        }

        if (images.Count == 0)
        {
            return items;
        }

        var merged = new List<ParentSiteItem>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            merged.Add(images.TryGetValue(i, out var image) ? items[i] with { ImageUrl = image } : items[i]);
        }

        return merged;
    }

    private static bool IsSameHost(string url, string expectedHost) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IdnHost.Equals(expectedHost, StringComparison.OrdinalIgnoreCase);

    private async Task<string?> GetStringAsync(string url, string expectedHost, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        if (response.RequestMessage?.RequestUri is { } final
            && !final.IdnHost.Equals(expectedHost, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Ana site isteği beklenmeyen konağa yönlendi: {Host}", final.IdnHost);
            return null;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (bytes.Length == 0 || bytes.Length > 700_000)
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(bytes);
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    private static string HostOf(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) ? uri.IdnHost : origin;
}
