using System.Net;
using System.Text.Json;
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

public class TeskilatAccountIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string ChildPassword = "AkhisarGiris!2026";
    private const string ChildName = "Akhisar";

    [Fact]
    public async Task Parent_can_create_and_close_a_child_closed_child_cannot_sign_in_and_child_cannot_open_accounts()
    {
        using var factory = CreateFactory();
        await SeedDistrictAccountsAsync(factory.Services);

        var parent = CreateClient(factory, allowRedirect: false);
        var accountsHtml = await OpenAccountsAsync(parent);
        Text(accountsHtml).Should().Contain(TeskilatAccounts.ParentName);
        Text(accountsHtml).Should().Contain(">parent<");
        Regex.Matches(accountsHtml, "<td>Yunusemre</td>").Should().HaveCount(1);
        var parentRow = Row(accountsHtml, TeskilatAccounts.ParentName);
        parentRow.Should().Contain(">parent<");
        parentRow.Should().NotContain("/hesaplar/");
        accountsHtml.Should().Contain("Hesabı aç");
        var childId = RowId(accountsHtml, ChildName);
        Text(Row(accountsHtml, ChildName)).Should().Contain("Kapalı");

        var opened = await parent.PostAsync(
            $"/teskilat-alani/hesaplar/{childId}/ac",
            Form(accountsHtml, ChildPassword));
        opened.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(opened).Should().Be("/teskilat-alani/hesaplar");
        Location(opened).Should().NotContain(ChildPassword);

        var afterOpen = await parent.GetStringAsync("/teskilat-alani/hesaplar");
        Text(afterOpen).Should().NotContain(ChildPassword);
        Text(Row(afterOpen, ChildName)).Should().Contain("Açık");
        await AssertStoredHashIsNotPasswordAsync(factory.Services, childId, ChildPassword);

        var child = CreateClient(factory, allowRedirect: false);
        var childHome = await SignInAsync(child, ChildName, ChildPassword);
        childHome.Should().Contain("Teşkilat alanı");
        childHome.Should().Contain(ChildName);
        childHome.Should().Contain(">child<");
        childHome.Should().Contain("Çıkış yap");
        childHome.Should().NotContain("Hesaplar");
        childHome.Should().NotContain("Hesabı aç");
        childHome.Should().NotContain(ChildPassword);

        var forbidden = await child.GetAsync("/teskilat-alani/hesaplar");
        forbidden.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(forbidden).Should().Be("/teskilat-alani");
        (await child.GetStringAsync("/teskilat-alani")).Should().NotContain("Hesabı aç");

        var blockedClose = await child.PostAsync(
            $"/teskilat-alani/hesaplar/{childId}/kapat",
            Form(childHome, null));
        blockedClose.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blockedClose).Should().Be("/teskilat-alani");
        (await ActiveAsync(factory.Services, childId)).Should().BeTrue();

        var closingPage = await parent.GetStringAsync("/teskilat-alani/hesaplar");
        var closed = await parent.PostAsync(
            $"/teskilat-alani/hesaplar/{childId}/kapat",
            Form(closingPage, null));
        closed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(closed).Should().Be("/teskilat-alani/hesaplar");
        Text(Row(await parent.GetStringAsync("/teskilat-alani/hesaplar"), ChildName)).Should().Contain("Kapalı");

        var rejected = await child.PostAsync("/teskilat-alani/giris", Form(await LoginHtmlAsync(child), ChildPassword, ChildName));
        rejected.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await rejected.Content.ReadAsStringAsync()).Should().Contain("Geçersiz giriş denemesi.");
        CookieNames(rejected).Should().NotContain(TeskilatAuth.CookieName);

        var stale = await child.GetAsync("/teskilat-alani");
        stale.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(stale).Should().StartWith("/teskilat-alani/giris");
    }

    private static async Task<string> OpenAccountsAsync(HttpClient parent)
    {
        var home = await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        home.Should().Contain("href=\"/teskilat-alani/hesaplar\"");
        return await parent.GetStringAsync("/teskilat-alani/hesaplar");
    }

    private static async Task<string> SignInAsync(HttpClient client, string name, string password)
    {
        var html = await LoginHtmlAsync(client);
        var response = await client.PostAsync("/teskilat-alani/giris", Form(html, password, name));
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(response).Should().Be("/teskilat-alani");
        return await client.GetStringAsync("/teskilat-alani");
    }

    private static async Task<string> LoginHtmlAsync(HttpClient client)
    {
        var response = await client.GetAsync("/teskilat-alani/giris");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task SeedDistrictAccountsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        foreach (var (name, slug) in ManisaDistrictCatalog.All)
        {
            db.Districts.Add(new District { Name = name, Slug = slug, IsActive = false });
        }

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
    }

    [Fact]
    public async Task Json_login_signs_in_and_lists_landing_assets_wrong_password_does_not()
    {
        using var factory = CreateFactory();
        await SeedDistrictAccountsAsync(factory.Services);

        var wrong = CreateClient(factory, allowRedirect: false);
        var refused = await JsonLoginAsync(wrong, TeskilatAccounts.ParentName, "yanlis-sifre");
        refused.Response.StatusCode.Should().Be(HttpStatusCode.OK);
        refused.Body.GetProperty("ok").GetBoolean().Should().BeFalse();
        refused.Body.GetProperty("error").GetString().Should().Be("Geçersiz giriş denemesi.");
        CookieNames(refused.Response).Should().NotContain(name => name.Contains("Teskilat", StringComparison.OrdinalIgnoreCase));
        (await wrong.GetAsync("/teskilat-alani")).StatusCode.Should().Be(HttpStatusCode.Redirect);

        var parent = CreateClient(factory, allowRedirect: false);
        var signed = await JsonLoginAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        signed.Body.GetProperty("ok").GetBoolean().Should().BeTrue();
        signed.Body.GetProperty("redirect").GetString().Should().Be("/teskilat-alani");
        signed.Body.GetProperty("map").GetString().Should().Be("/img/map/");
        var parentAssets = signed.Body.GetProperty("preload").EnumerateArray().Select(item => item.GetString()!).ToList();
        parentAssets.Should().Contain(url => url.StartsWith("/js/teskilat-map-25d.js?v=", StringComparison.Ordinal));
        parentAssets.Should().Contain(url => url.StartsWith("/css/teskilat-map-25d.css?v=", StringComparison.Ordinal));
        parentAssets.Should().Contain("/img/map/districts.json");
        var map = await parent.GetStringAsync("/teskilat-alani");
        foreach (var versioned in parentAssets.Where(url => url.Contains("?v=", StringComparison.Ordinal)))
        {
            map.Should().Contain(versioned.Replace("&", "&amp;", StringComparison.Ordinal));
        }

        var accountsHtml = await parent.GetStringAsync("/teskilat-alani/hesaplar");
        var opened = await parent.PostAsync(
            $"/teskilat-alani/hesaplar/{RowId(accountsHtml, ChildName)}/ac",
            Form(accountsHtml, ChildPassword));
        opened.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var child = CreateClient(factory, allowRedirect: false);
        var childSigned = await JsonLoginAsync(child, ChildName, ChildPassword);
        childSigned.Body.GetProperty("ok").GetBoolean().Should().BeTrue();
        childSigned.Body.GetProperty("map").ValueKind.Should().Be(JsonValueKind.Null);
        childSigned.Body.GetProperty("preload").EnumerateArray().Select(item => item.GetString()!)
            .Should().NotContain(url => url.Contains("map", StringComparison.OrdinalIgnoreCase));
        (await child.GetAsync("/teskilat-alani")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Korunan sayfadan atılınca giriş adresi ?ReturnUrl= taşır; çerez işleyicisi oradaki girişi kendiliğinden
        // yönlendirmeye çevirmemeli, yoksa kurt animasyonu JSON yerine sayfa alıp düz forma düşer.
        var bounced = CreateClient(factory, allowRedirect: false);
        var fromReturnUrl = await JsonLoginAsync(bounced, TeskilatAccounts.ParentName, ParentPassword, "/teskilat-alani/giris?ReturnUrl=%2Fteskilat-alani");
        fromReturnUrl.Body.GetProperty("ok").GetBoolean().Should().BeTrue();
        fromReturnUrl.Response.Headers.Location.Should().BeNull();
        (await bounced.GetAsync("/teskilat-alani")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<(HttpResponseMessage Response, JsonElement Body)> JsonLoginAsync(
        HttpClient client,
        string name,
        string password,
        string path = "/teskilat-alani/giris")
    {
        var html = await LoginHtmlAsync(client);
        var response = await client.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Name"] = name,
            ["Password"] = password,
            ["yanit"] = "json",
        }));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response, document.RootElement.Clone());
    }

    private static async Task AssertStoredHashIsNotPasswordAsync(IServiceProvider services, int id, string password)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var account = await db.TeskilatAccounts.SingleAsync(candidate => candidate.Id == id);
        account.IsActive.Should().BeTrue();
        account.Rank.Should().Be(TeskilatRank.Child);
        account.PasswordHash.Should().NotBeNullOrEmpty();
        account.PasswordHash.Should().NotBe(password);
        account.PasswordHash.Should().NotContain(password);
    }

    private static async Task<bool> ActiveAsync(IServiceProvider services, int id)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatAccounts.Where(account => account.Id == id).Select(account => account.IsActive).SingleAsync();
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

    private static int RowId(string html, string name)
    {
        var id = Regex.Match(Row(html, name), @"/hesaplar/(\d+)/").Groups[1].Value;
        id.Should().NotBeNullOrEmpty();
        return int.Parse(id, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static FormUrlEncodedContent Form(string html, string? password, string? name = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(html),
        };
        if (name is not null)
        {
            fields["Name"] = name;
        }

        if (password is not null)
        {
            fields["password"] = password;
            fields["Password"] = password;
        }

        return new FormUrlEncodedContent(fields);
    }

    private static string Token(string html)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        token.Should().NotBeNullOrEmpty();
        return token;
    }

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private static string Location(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    private static IEnumerable<string> CookieNames(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(value => value.Split('=', 2)[0])
            : [];

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Server=test;Database=test;Trusted_Connection=True;TrustServerCertificate=True");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", Guid.NewGuid().ToString());
            builder.UseSetting("RateLimit:LoginPerMinutePerIp", "30");
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, bool allowRedirect) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = allowRedirect,
            HandleCookies = true,
        });
}
