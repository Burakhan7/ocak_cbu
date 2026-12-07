using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UOM.Domain.Entities;
using UOM.Infrastructure.Persistence;

namespace UOM.Web.IntegrationTests;

public class DistrictMapHomeTests
{
    private static readonly (string Name, string Slug)[] Districts =
    [
        ("Ahmetli", "ahmetli"),
        ("Akhisar", "akhisar"),
        ("Alaşehir", "alasehir"),
        ("Demirci", "demirci"),
        ("Gölmarmara", "golmarmara"),
        ("Gördes", "gordes"),
        ("Kırkağaç", "kirkagac"),
        ("Köprübaşı", "koprubasi"),
        ("Kula", "kula"),
        ("Salihli", "salihli"),
        ("Sarıgöl", "sarigol"),
        ("Saruhanlı", "saruhanli"),
        ("Selendi", "selendi"),
        ("Soma", "soma"),
        ("Şehzadeler", "sehzadeler"),
        ("Turgutlu", "turgutlu"),
        ("Yunusemre", "yunusemre"),
    ];

    [Fact]
    public async Task Home_without_districts_does_not_ask_for_a_district()
    {
        using var factory = CreateFactory(Guid.NewGuid().ToString());
        await SeedSiteAsync(factory.Services);

        var html = await factory.CreateClient().GetStringAsync("/");

        html.Should().NotContain("Ocağa uğra");
        html.Should().Contain("Ocağa Uğra");
        html.Should().NotContain("data-district-explorer");
        html.Should().NotContain("Bilgilerini görmek için haritadan bir ilçe seçin.");
    }

    [Fact]
    public async Task Home_map_uses_real_districts_and_keeps_unpublished_fields_quiet()
    {
        using var withKey = CreateFactory(Guid.NewGuid().ToString(), "test-key");
        await SeedDistrictsAsync(withKey.Services);
        var client = withKey.CreateClient();
        var html = await client.GetStringAsync("/");

        var parentAt = html.IndexOf("Genel Merkez'den", StringComparison.Ordinal);
        var mapAt = html.IndexOf("data-district-explorer", StringComparison.Ordinal);
        var footerAt = html.IndexOf("<footer", StringComparison.Ordinal);
        parentAt.Should().BeGreaterThanOrEqualTo(0);
        mapAt.Should().BeGreaterThan(parentAt);
        footerAt.Should().BeGreaterThan(mapAt);
        html.Should().NotContain("Ocağa uğra");
        html.Should().NotContain("Yol tarifi al");
        html.Should().NotContain("Adres bilgisi yakında eklenecek.");

        html.Should().Contain("Bilgilerini görmek için haritadan bir ilçe seçin.");
        html.Should().Contain("Manisa ilçeleri");
        html.Should().Contain("type=\"button\"");
        html.Should().Contain("aria-pressed=\"false\"");
        html.Should().NotContain("Uydurma İlçe");
        html.Should().NotContain("Uydurma Başkan");
        html.Should().NotContain("Soma Gizli");
        html.Should().NotContain("map-ui-reference");
        html.Should().NotContain("manisa-districts-reference");

        var decoded = System.Net.WebUtility.HtmlDecode(html);
        foreach (var (name, slug) in Districts)
        {
            html.Should().Contain($"data-slug=\"{slug}\"");
            decoded.Should().Contain($"aria-label=\"{name}\"");
        }

        var akhisar = System.Net.WebUtility.HtmlDecode(Button(html, "akhisar"));
        akhisar.Should().Contain("data-president=\"Akhisar Başkan\"");
        akhisar.Should().Contain("data-address=\"Test Mah. No:1\"");
        akhisar.Should().Contain("data-phone=\"0236 111 22 33\"");
        akhisar.Should().Contain("data-lat=\"38.91\"");
        akhisar.Should().Contain("data-lng=\"27.84\"");

        var ahmetli = Button(html, "ahmetli");
        ahmetli.Should().NotContain("data-president");
        ahmetli.Should().NotContain("data-address");
        ahmetli.Should().NotContain("data-phone");
        ahmetli.Should().NotContain("data-lat");
        ahmetli.Should().NotContain("data-lng");

        var soma = Button(html, "soma");
        soma.Should().Contain("aria-label=\"Soma\"");
        soma.Should().NotContain("data-president");
        soma.Should().NotContain("data-lat");
        soma.Should().NotContain("data-address");
        soma.Should().NotContain("data-phone");

        html.Should().Contain("data-uom-maps-key=\"test-key\"");
        html.Should().Contain("Bu ilçeye ait bilgiler yüklenmedi.");
        html.Should().Contain("/js/district-map.js");
        html.Should().Contain("/js/google-maps.js");
        html.Should().Contain("/js/map-viewport.js");
        html.Should().NotContain("data-mode=");

        var css = await client.GetStringAsync("/css/site.css");
        css.Should().Contain("overflow-x: clip");
        css.Should().Contain("backdrop-filter: none");
        var publicHeader = css.IndexOf("body.public-site .site-header", StringComparison.Ordinal);
        var headerRule = css[publicHeader..css.IndexOf('}', publicHeader)];
        headerRule.Should().Contain("backdrop-filter: none");
        headerRule.Should().NotContain("blur(");
        css.Should().Contain(".home-page .site-main .card:hover");
        css.Should().Contain("transform: none");
        css.Should().Contain(".manisa-map__district.is-labeled .manisa-map__label");
        css.Should().NotContain(".manisa-map__district.is-labeled path");
        css.Should().NotContain(".manisa-map__district.is-labeled .manisa-map__shape");
        html.Should().Contain("site-header");

        using var missingKey = CreateFactory(Guid.NewGuid().ToString());
        await SeedDistrictsAsync(missingKey.Services);
        var quiet = await missingKey.CreateClient().GetStringAsync("/");
        quiet.Should().Contain("data-lat=\"38.91\"");
        quiet.Should().NotContain("data-uom-maps-key");
        quiet.Should().NotContain("/js/google-maps.js");
        quiet.Should().Contain("/js/district-map.js");
        var script = await missingKey.CreateClient().GetStringAsync("/js/district-map.js");
        script.Should().Contain("Google Haritalar anahtarı tanımlı değil. Harita gösterilemiyor.");
        script.Should().Contain("is-labeled");
        script.Should().Contain("data-district-missing");
        script.Should().Contain("hasDistrictDetails");
    }

    private static string Button(string html, string slug)
    {
        var marker = $"data-slug=\"{slug}\"";
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var start = html.LastIndexOf("<button", at, StringComparison.Ordinal);
        var end = html.IndexOf("</button>", at, StringComparison.Ordinal);
        return html[start..(end + "</button>".Length)];
    }

    private static WebApplicationFactory<Program> CreateFactory(string dbName, string? mapsKey = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "tests");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", dbName);
            if (!string.IsNullOrWhiteSpace(mapsKey))
            {
                builder.UseSetting("GoogleMaps:ApiKey", mapsKey);
            }
        });

    private static async Task SeedSiteAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.SiteSettings.Add(new SiteSettings { SiteName = "Test Site" });
        await db.SaveChangesAsync();
    }

    private static async Task SeedDistrictsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.SiteSettings.Add(new SiteSettings { SiteName = "Test Site", Address = "Ocak adresi" });

        var order = 0;
        foreach (var (name, slug) in Districts)
        {
            order++;
            db.Districts.Add(new District
            {
                Name = name,
                Slug = slug,
                Order = order,
                IsActive = slug is "akhisar" or "ahmetli",
            });
        }

        db.Districts.Add(new District
        {
            Name = "Uydurma İlçe",
            Slug = "uydurma",
            PresidentName = "Uydurma Başkan",
            Address = "Olmayan adres",
            Phone = "0000",
            IsActive = true,
            Latitude = 38.6,
            Longitude = 27.4,
        });

        await db.SaveChangesAsync();

        var akhisar = await db.Districts.SingleAsync(d => d.Slug == "akhisar");
        akhisar.PresidentName = "Akhisar Başkan";
        akhisar.Address = "Test Mah. No:1";
        akhisar.Phone = "0236 111 22 33";
        akhisar.Latitude = 38.91;
        akhisar.Longitude = 27.84;

        var soma = await db.Districts.SingleAsync(d => d.Slug == "soma");
        soma.IsActive = false;
        soma.PresidentName = "Soma Gizli";
        soma.Address = "Gizli adres";
        soma.Phone = "0236 999 99 99";
        soma.Latitude = 39.18;
        soma.Longitude = 27.61;

        await db.SaveChangesAsync();
    }
}
