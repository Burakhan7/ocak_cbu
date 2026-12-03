using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UOM.Domain.Constants;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Identity;
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Persistence.Seed;

namespace UOM.Web.IntegrationTests;

public class TeskilatParentScreenIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string ChildPassword = "AhmetliMerkez!2026";
    private const string MessageBody = "Merkezden selam";
    private const string TaskTitle = "Pano kontrolu";
    private const string TaskBody = "Ahmetli panosunu kontrol etsin";

    [Fact]
    public async Task Parent_runs_the_existing_work_from_one_screen_and_child_is_refused()
    {
        using var factory = CreateFactory();
        var (ahmetliId, akhisarId) = await SeedAsync(factory.Services);

        var parent = CreateClient(factory);
        var home = await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        home.Should().Contain("href=\"/teskilat-alani/merkez\"");

        var screen = await parent.GetStringAsync("/teskilat-alani/merkez");
        var text = Text(screen);
        text.Should().Contain("Hesaplar");
        text.Should().Contain("İlçeler arası iletişim");
        text.Should().Contain("Yazışmalar");
        text.Should().Contain("Görevler");
        text.Should().Contain("Ahmetli");
        text.Should().Contain("Akhisar");

        var opened = await parent.PostAsync(
            $"/teskilat-alani/merkez/hesaplar/{ahmetliId}/ac",
            Fields(screen, ("password", ChildPassword)));
        opened.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(opened).Should().Be("/teskilat-alani/merkez");
        var afterOpen = await parent.GetStringAsync("/teskilat-alani/merkez");
        afterOpen.Should().NotContain(ChildPassword);
        Text(Row(afterOpen, "Ahmetli")).Should().Contain("Açık");

        var child = CreateClient(factory);
        var childHome = await SignInAsync(child, "Ahmetli", ChildPassword);
        childHome.Should().NotContain("href=\"/teskilat-alani/merkez\"");
        var refused = await child.GetAsync("/teskilat-alani/merkez");
        refused.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(refused).Should().Be("/teskilat-alani");
        var blockedSwitch = await child.PostAsync(
            "/teskilat-alani/merkez/izinler/anahtar",
            Fields(childHome, ("enabled", "false")));
        blockedSwitch.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blockedSwitch).Should().Be("/teskilat-alani");
        (await SwitchEnabledAsync(factory.Services)).Should().BeTrue();

        var pairId = PairId(afterOpen, "Ahmetli", "Akhisar");
        var closed = await parent.PostAsync($"/teskilat-alani/merkez/izinler/{pairId}/kapat", Fields(afterOpen));
        closed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(closed).Should().Be("/teskilat-alani/merkez");
        (await CanSendAsync(factory.Services, ahmetliId, akhisarId)).Should().BeFalse();
        (await CanSendAsync(factory.Services, akhisarId, ahmetliId)).Should().BeTrue();

        var afterPair = await parent.GetStringAsync("/teskilat-alani/merkez");
        var sent = await parent.PostAsync(
            "/teskilat-alani/merkez/yazismalar",
            Fields(afterPair, ("recipientId", ahmetliId.ToString()), ("body", MessageBody)));
        sent.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(sent).Should().Be("/teskilat-alani/merkez");
        Text(await parent.GetStringAsync("/teskilat-alani/merkez")).Should().Contain(MessageBody);
        Text(await child.GetStringAsync("/teskilat-alani/yazismalar")).Should().Contain(MessageBody);

        var afterMessage = await parent.GetStringAsync("/teskilat-alani/merkez");
        var assigned = await parent.PostAsync(
            "/teskilat-alani/merkez/gorevler",
            Fields(afterMessage, ("assigneeId", ahmetliId.ToString()), ("title", TaskTitle), ("body", TaskBody)));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(assigned).Should().Be("/teskilat-alani/merkez");
        var done = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        done.Should().Contain(TaskTitle);
        done.Should().Contain(TaskBody);
        Text(await child.GetStringAsync("/teskilat-alani/gorevler")).Should().Contain(TaskTitle);

        var switched = await parent.PostAsync(
            "/teskilat-alani/merkez/izinler/anahtar",
            Fields(await parent.GetStringAsync("/teskilat-alani/merkez"), ("enabled", "false")));
        switched.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await SwitchEnabledAsync(factory.Services)).Should().BeFalse();
        (await CanSendAsync(factory.Services, akhisarId, ahmetliId)).Should().BeFalse();
        (await CanSendAsync(factory.Services, await ParentIdAsync(factory.Services), ahmetliId)).Should().BeTrue();
    }

    private static async Task<(int AhmetliId, int AkhisarId)> SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Districts.Add(new District { Name = "Ahmetli", Slug = "ahmetli", IsActive = false });
        db.Districts.Add(new District { Name = "Akhisar", Slug = "akhisar", IsActive = false });
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<TeskilatAccount>>();
        var parent = new TeskilatAccount
        {
            Name = TeskilatAccounts.ParentName,
            NormalizedName = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName),
            Rank = TeskilatRank.Parent,
            IsActive = true,
        };
        parent.PasswordHash = hasher.HashPassword(parent, ParentPassword);
        db.TeskilatAccounts.Add(parent);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<TeskilatParentBootstrap>().EnsureAsync();
        var ahmetliId = await db.TeskilatAccounts.Where(account => account.Name == "Ahmetli").Select(account => account.Id).SingleAsync();
        var akhisarId = await db.TeskilatAccounts.Where(account => account.Name == "Akhisar").Select(account => account.Id).SingleAsync();
        return (ahmetliId, akhisarId);
    }

    private static async Task<bool> SwitchEnabledAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TeskilatPermissionService>().ChildToChildEnabledAsync();
    }

    private static async Task<bool> CanSendAsync(IServiceProvider services, int fromId, int toId)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TeskilatSendPolicy>().CanSendAsync(fromId, toId);
    }

    private static async Task<int> ParentIdAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatAccounts.Where(account => account.Rank == TeskilatRank.Parent).Select(account => account.Id).SingleAsync();
    }

    private static async Task<string> SignInAsync(HttpClient client, string name, string password)
    {
        var login = await client.GetAsync("/teskilat-alani/giris");
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await login.Content.ReadAsStringAsync();
        var response = await client.PostAsync("/teskilat-alani/giris", Fields(html, ("Name", name), ("Password", password)));
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(response).Should().Be("/teskilat-alani");
        return await client.GetStringAsync("/teskilat-alani");
    }

    private static string Row(string html, string name)
    {
        var marker = $">{name}<";
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var start = html.LastIndexOf("<tr", at, StringComparison.Ordinal);
        var end = html.IndexOf("</tr>", at, StringComparison.Ordinal);
        return html[start..end];
    }

    private static int PairId(string html, string from, string to)
    {
        var needle = $">{from}</td>";
        var index = 0;
        while (index < html.Length)
        {
            var at = html.IndexOf(needle, index, StringComparison.Ordinal);
            at.Should().BeGreaterThanOrEqualTo(0);
            var start = html.LastIndexOf("<tr", at, StringComparison.Ordinal);
            var end = html.IndexOf("</tr>", at, StringComparison.Ordinal);
            var row = html[start..end];
            var fromAt = row.IndexOf($">{from}</td>", StringComparison.Ordinal);
            var toAt = row.IndexOf($">{to}</td>", StringComparison.Ordinal);
            if (fromAt >= 0 && toAt > fromAt)
            {
                var id = Regex.Match(row, @"/merkez/izinler/(\d+)/").Groups[1].Value;
                id.Should().NotBeNullOrEmpty();
                return int.Parse(id, System.Globalization.CultureInfo.InvariantCulture);
            }

            index = end + 5;
        }

        throw new InvalidOperationException("Pair row was not found.");
    }

    private static FormUrlEncodedContent Fields(string html, params (string Name, string Value)[] extra)
    {
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value,
        };
        fields["__RequestVerificationToken"].Should().NotBeNullOrEmpty();
        foreach (var (name, value) in extra)
        {
            fields[name] = value;
        }

        return new FormUrlEncodedContent(fields);
    }

    private static string Text(string html) => System.Net.WebUtility.HtmlDecode(html);

    private static string Location(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Server=test;Database=test;Trusted_Connection=True;TrustServerCertificate=True");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", Guid.NewGuid().ToString());
            builder.UseSetting("RateLimit:LoginPerMinutePerIp", "30");
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
}
