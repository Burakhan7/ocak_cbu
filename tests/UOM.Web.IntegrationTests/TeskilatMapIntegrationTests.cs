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
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Persistence.Seed;

namespace UOM.Web.IntegrationTests;

public class TeskilatMapIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string ChildPassword = "AhmetliHarita!2026";

    [Fact]
    public async Task Parent_welcome_includes_the_map_module_and_geojson_and_pano_and_a_child_do_not()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);

        var parent = CreateClient(factory);
        var welcome = await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        welcome.Should().Contain("teskilat-map.js");
        welcome.Should().Contain("type=\"module\"");
        welcome.Should().Contain("type=\"importmap\"");
        welcome.Should().Contain("https://cdn.jsdelivr.net/npm/three@0.170.0/build/three.module.js");
        welcome.Should().Contain("data-geojson=\"/maps/manisa-ilceler.geojson\"");
        welcome.Should().Contain("teskilat-dialog.js");
        welcome.Should().Contain("id=\"teskilat-dialog\"");
        welcome.Should().NotContain("tailwind");
        welcome.Should().NotContain("unpkg.com");

        var pano = await parent.GetStringAsync("/teskilat-alani/merkez");
        pano.Should().NotContain("teskilat-map.js");
        pano.Should().NotContain("type=\"importmap\"");
        pano.Should().NotContain("three@0.170.0");
        pano.Should().NotContain("manisa-ilceler.geojson");
        pano.Should().NotContain("teskilat-board--map");
        pano.Should().Contain("teskilat-pool.js");
        pano.Should().Contain("id=\"teskilat-dialog\"");
        pano.Should().Contain("Görev ekle");

        var hud = Between(welcome, "teskilat-map__hud", "teskilat-map__stage");
        hud.Should().Contain("Teşkilat alanı");
        hud.Should().Contain("Giriş yapan:");
        hud.Should().Contain(">Yunusemre<");
        hud.Should().Contain("Rütbe:");
        hud.Should().Contain(">parent<");
        hud.Should().NotContain("Şehzadeler");

        var css = await parent.GetStringAsync("/css/site.css");
        css.Should().Contain("body.teskilat-board--map");
        css.Should().Contain("width: 100vw");
        css.Should().Contain("calc(100vh - var(--teskilat-nav-h, 4.5rem))");
        css.Should().Contain("overflow: hidden");

        var geoResponse = await parent.GetAsync("/maps/manisa-ilceler.geojson");
        geoResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        geoResponse.Content.Headers.ContentType!.MediaType.Should().Be("application/geo+json");
        using var geo = JsonDocument.Parse(await geoResponse.Content.ReadAsStringAsync());
        geo.RootElement.GetProperty("source").GetString().Should().Contain("topografya/veri");
        geo.RootElement.GetProperty("source").GetString().Should().Contain("v2026.10.0");
        geo.RootElement.GetProperty("sourceUrl").GetString().Should().Contain("sinirlar/ilce/45.topo.json");
        var features = geo.RootElement.GetProperty("features");
        features.GetArrayLength().Should().Be(ManisaDistrictCatalog.All.Length);
        var slugs = features.EnumerateArray()
            .Select(feature => feature.GetProperty("properties").GetProperty("slug").GetString())
            .ToList();
        slugs.Should().BeEquivalentTo(ManisaDistrictCatalog.All.Select(district => district.Slug));
        var yunusemre = features.EnumerateArray().Single(feature =>
            feature.GetProperty("properties").GetProperty("slug").GetString() == "yunusemre");
        yunusemre.GetProperty("geometry").GetProperty("type").GetString().Should().Be("Polygon");
        yunusemre.GetProperty("geometry").GetProperty("coordinates")[0].GetArrayLength().Should().BeGreaterThan(30);
        var neighbors = yunusemre.GetProperty("properties").GetProperty("neighbors").EnumerateArray()
            .Select(item => item.GetString())
            .ToList();
        neighbors.Should().Contain("sehzadeler");
        neighbors.Should().NotContain("soma");

        var accounts = await parent.GetStringAsync("/teskilat-alani/hesaplar");
        var opened = await parent.PostAsync(
            $"/teskilat-alani/hesaplar/{ahmetliId}/ac",
            Fields(accounts, ("password", ChildPassword)));
        opened.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var child = CreateClient(factory);
        var childHome = await SignInAsync(child, "Ahmetli", ChildPassword);
        childHome.Should().NotContain("teskilat-map.js");
        childHome.Should().NotContain("manisa-ilceler.geojson");
        childHome.Should().NotContain("three@0.170.0");

        var refused = await child.GetAsync("/teskilat-alani/merkez");
        refused.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(refused).Should().Be("/teskilat-alani");
        (await refused.Content.ReadAsStringAsync()).Should().NotContain("teskilat-map.js");
        (await refused.Content.ReadAsStringAsync()).Should().NotContain("manisa-ilceler.geojson");

        var district = await child.GetAsync("/teskilat-alani/ilce/ahmetli");
        district.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(district).Should().Be("/teskilat-alani");

        var home = await CreateClient(factory).GetStringAsync("/");
        home.Should().NotContain("teskilat-map.js");
        home.Should().NotContain("manisa-ilceler.geojson");
    }

    private static async Task<int> SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Districts.Add(new District { Name = "Ahmetli", Slug = "ahmetli", IsActive = false });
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
        return await db.TeskilatAccounts.Where(item => item.Name == "Ahmetli").Select(item => item.Id).SingleAsync();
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

    private static string Between(string html, string start, string end)
    {
        var at = html.IndexOf(start, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var to = html.IndexOf(end, at, StringComparison.Ordinal);
        to.Should().BeGreaterThan(at);
        return html[at..to];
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
