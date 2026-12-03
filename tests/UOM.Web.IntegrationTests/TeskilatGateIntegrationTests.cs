using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using UOM.Domain.Constants;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Identity;
using UOM.Infrastructure.Persistence;

namespace UOM.Web.IntegrationTests;

public class TeskilatGateIntegrationTests
{
    private const string Password = "TeskilatGate!Test-2026";
    private const string AdminEmail = "admin-gate@ulkuocaklari.local";
    private const string AdminPassword = "ChangeMe!SecurePass12";
    private const string IdentityCookieName = ".AspNetCore.Identity.Application";

    [Fact]
    public async Task Public_pages_link_yonetici_girisi_to_the_shared_teskilat_login()
    {
        using var factory = CreateFactory();
        var client = CreateClient(factory);

        foreach (var path in new[] { "/", "/haberler", "/teskilat", "/iletisim" })
        {
            var html = await client.GetStringAsync(path);
            html.Should().Contain("href=\"/teskilat-alani/giris\"");
            html.Should().Contain("Yönetici girişi");
            html.IndexOf("Yönetici girişi", StringComparison.Ordinal)
                .Should().BeGreaterThan(html.IndexOf("Ocağa Uğra", StringComparison.Ordinal));
            html.Should().NotContain("href=\"/yonetim");
        }
    }

    [Fact]
    public async Task Wrong_password_stays_out_and_valid_account_opens_teskilat_home_without_admin_cookie()
    {
        using var factory = CreateFactory();
        await SeedParentAsync(factory.Services, Password);
        var client = CreateClient(factory, allowRedirect: false);

        var loginPage = await client.GetAsync("/teskilat-alani/giris");
        loginPage.StatusCode.Should().Be(HttpStatusCode.OK);
        var loginHtml = await loginPage.Content.ReadAsStringAsync();
        loginHtml.Should().Contain("Yönetici girişi");
        loginHtml.Should().Contain("Teşkilat hesabı");
        Text(loginHtml).Should().Contain($"Teşkilat adı: {TeskilatAccounts.ParentName}");
        Text(loginHtml).Should().Contain("Teşkilat adı: Yunusemre");
        Text(loginHtml).Should().NotContain("Manisa Yunusemre Merkez Teşkilatı");
        loginHtml.Should().NotContain("/yonetim");

        var wrong = await client.PostAsync("/teskilat-alani/giris", Form(loginHtml, TeskilatAccounts.ParentName, "yanlis-sifre"));
        wrong.StatusCode.Should().Be(HttpStatusCode.OK);
        var wrongHtml = await wrong.Content.ReadAsStringAsync();
        Text(wrongHtml).Should().Contain("Geçersiz giriş denemesi.");
        wrongHtml.Should().NotContain("Teşkilat alanı");
        CookieNames(wrong).Should().NotContain(TeskilatAuth.CookieName);
        CookieNames(wrong).Should().NotContain(IdentityCookieName);

        var right = await client.PostAsync(
            "/teskilat-alani/giris",
            Form(wrongHtml, TeskilatAccounts.ParentName, Password));
        right.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(right).Should().Be("/teskilat-alani");
        CookieNames(right).Should().Contain(TeskilatAuth.CookieName);
        CookieNames(right).Should().NotContain(IdentityCookieName);

        var home = await client.GetAsync("/teskilat-alani");
        home.StatusCode.Should().Be(HttpStatusCode.OK);
        var homeHtml = await home.Content.ReadAsStringAsync();
        var homeText = Text(homeHtml);
        homeText.Should().Contain("Teşkilat alanı");
        homeText.Should().Contain(TeskilatAccounts.ParentName);
        homeText.Should().Contain("parent");
        homeText.Should().Contain("Çıkış yap");
        homeHtml.Should().NotContain("/yonetim");

        var admin = await client.GetAsync("/yonetim");
        admin.StatusCode.Should().Be(HttpStatusCode.Redirect);
        admin.Headers.Location!.OriginalString.Should().Contain("/yonetim/hesap/giris");

        var loggedOut = await client.PostAsync("/teskilat-alani/cikis", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(homeHtml),
        }));
        loggedOut.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(loggedOut).Should().Be("/teskilat-alani/giris");
        var afterLogout = await client.GetAsync("/teskilat-alani");
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(afterLogout).Should().StartWith("/teskilat-alani/giris");
    }

    [Fact]
    public async Task Admin_login_still_uses_its_own_cookie_and_does_not_open_teskilat_home()
    {
        using var factory = CreateFactory();
        await SeedAdminAsync(factory.Services);
        var client = CreateClient(factory, allowRedirect: false);

        var login = await client.GetAsync("/yonetim/hesap/giris");
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await login.Content.ReadAsStringAsync();
        html.Should().Contain("Yönetim");

        var posted = await client.PostAsync("/yonetim/hesap/giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Email"] = AdminEmail,
            ["Password"] = AdminPassword,
            ["ReturnUrl"] = "/yonetim",
        }));

        posted.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(posted).Should().Be("/yonetim");
        CookieNames(posted).Should().Contain(IdentityCookieName);
        CookieNames(posted).Should().NotContain(TeskilatAuth.CookieName);

        var teskilat = await client.GetAsync("/teskilat-alani");
        teskilat.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var teskilatLocation = Location(teskilat);
        teskilatLocation.Should().StartWith("/teskilat-alani/giris");
        teskilatLocation.Should().NotContain("/yonetim");
    }

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Server=test;Database=test;Trusted_Connection=True;TrustServerCertificate=True");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", Guid.NewGuid().ToString());
            builder.UseSetting("RateLimit:LoginPerMinutePerIp", "30");
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, bool allowRedirect = true) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = allowRedirect,
            HandleCookies = true,
        });

    private static async Task SeedParentAsync(IServiceProvider services, string password)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<TeskilatAccount>>();
        var account = new TeskilatAccount
        {
            Name = TeskilatAccounts.ParentName,
            NormalizedName = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName),
            Rank = TeskilatRank.Parent,
            IsActive = true,
        };
        account.PasswordHash = hasher.HashPassword(account, password);
        db.TeskilatAccounts.Add(account);
        await db.SaveChangesAsync();
    }

    private static async Task SeedAdminAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await users.CreateAsync(new ApplicationUser
        {
            UserName = AdminEmail,
            Email = AdminEmail,
            EmailConfirmed = true,
        }, AdminPassword);
        result.Succeeded.Should().BeTrue(string.Join(", ", result.Errors.Select(error => error.Description)));
    }

    private static FormUrlEncodedContent Form(string html, string name, string password) =>
        new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Name"] = name,
            ["Password"] = password,
        });

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private static string Location(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    private static string Token(string html)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        token.Should().NotBeNullOrEmpty();
        return token;
    }

    private static IEnumerable<string> CookieNames(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(value => value.Split('=', 2)[0])
            : [];
}
