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

public class TeskilatPermissionIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string ChildPassword = "AhmetliGiris!2026";

    [Fact]
    public async Task Parent_edits_permissions_and_child_cannot_open_or_change_them()
    {
        using var factory = CreateFactory();
        var (ahmetliId, akhisarId, parentId) = await SeedAsync(factory.Services);

        var parent = CreateClient(factory);
        var home = await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        home.Should().Contain("href=\"/teskilat-alani/izinler\"");
        var page = await parent.GetStringAsync("/teskilat-alani/izinler");
        page.Should().Contain("İlçeler arası iletişim");
        page.Should().Contain("Ahmetli");
        page.Should().Contain("Akhisar");
        page.Should().NotContain(TeskilatAccounts.ParentName);
        page.Should().NotContain(ChildPassword);

        var child = CreateClient(factory);
        var childHome = await SignInAsync(child, "Ahmetli", ChildPassword);
        childHome.Should().NotContain("İzinler");
        childHome.Should().NotContain("Hesabı aç");
        var denied = await child.GetAsync("/teskilat-alani/izinler");
        denied.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(denied).Should().Be("/teskilat-alani");

        var blocked = await child.PostAsync("/teskilat-alani/izinler/anahtar", Fields(childHome, ("enabled", "false")));
        blocked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blocked).Should().Be("/teskilat-alani");
        (await SwitchEnabledAsync(factory.Services)).Should().BeTrue();

        var pairId = PairId(page, "Ahmetli", "Akhisar");
        var closed = await parent.PostAsync($"/teskilat-alani/izinler/{pairId}/kapat", Fields(page));
        closed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(closed).Should().Be("/teskilat-alani/izinler");

        (await CanSendAsync(factory.Services, ahmetliId, akhisarId)).Should().BeFalse();
        (await CanSendAsync(factory.Services, akhisarId, ahmetliId)).Should().BeTrue();
        (await CanSendAsync(factory.Services, parentId, ahmetliId)).Should().BeTrue();
        (await CanSendAsync(factory.Services, parentId, akhisarId)).Should().BeTrue();

        var afterClose = await parent.GetStringAsync("/teskilat-alani/izinler");
        var switched = await parent.PostAsync("/teskilat-alani/izinler/anahtar", Fields(afterClose, ("enabled", "false")));
        switched.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await CanSendAsync(factory.Services, akhisarId, ahmetliId)).Should().BeFalse();
        (await CanSendAsync(factory.Services, ahmetliId, parentId)).Should().BeTrue();
        (await CanSendAsync(factory.Services, parentId, akhisarId)).Should().BeTrue();
    }

    private static async Task<bool> CanSendAsync(IServiceProvider services, int fromId, int toId)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TeskilatSendPolicy>().CanSendAsync(fromId, toId);
    }

    private static async Task<(int AhmetliId, int AkhisarId, int ParentId)> SeedAsync(IServiceProvider services)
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

        var ahmetli = await db.TeskilatAccounts.SingleAsync(account => account.Name == "Ahmetli");
        ahmetli.IsActive = true;
        ahmetli.PasswordHash = hasher.HashPassword(ahmetli, ChildPassword);
        await db.SaveChangesAsync();
        var akhisarId = await db.TeskilatAccounts.Where(account => account.Name == "Akhisar").Select(account => account.Id).SingleAsync();
        return (ahmetli.Id, akhisarId, parent.Id);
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

    private static async Task<bool> SwitchEnabledAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatCommunicationSettings.Select(setting => setting.ChildToChildEnabled).SingleAsync();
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
                var id = Regex.Match(row, @"/izinler/(\d+)/").Groups[1].Value;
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
