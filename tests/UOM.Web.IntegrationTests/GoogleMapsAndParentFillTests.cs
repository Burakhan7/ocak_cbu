using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UOM.Application.Features.Public;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;

namespace UOM.Web.IntegrationTests;

public class GoogleMapsAndParentFillTests
{
    [Fact]
    public async Task District_map_uses_google_maps_or_a_turkish_notice()
    {
        using var missingKey = CreateFactory(Guid.NewGuid().ToString());
        await SeedDistrictAsync(missingKey.Services);
        var withoutKey = await missingKey.CreateClient().GetStringAsync("/teskilat");
        withoutKey.Should().Contain("Google Haritalar anahtarı tanımlı değil. Harita gösterilemiyor.");
        withoutKey.Should().Contain("alert-warning");
        withoutKey.Should().NotContain("data-uom-map");
        withoutKey.Should().NotContain("leaflet");
        withoutKey.Should().NotContain("maps/api/js");

        using var withKey = CreateFactory(Guid.NewGuid().ToString(), "test-key");
        await SeedDistrictAsync(withKey.Services);
        var client = withKey.CreateClient();
        var html = await client.GetStringAsync("/teskilat");
        html.Should().Contain("data-uom-map");
        html.Should().Contain("data-api-key=\"test-key\"");
        html.Should().Contain("/js/map-viewport.js");
        html.Should().Contain("/js/google-maps.js");
        html.Should().NotContain("unsafe-eval");
        html.Should().NotContain("Google Haritalar anahtarı tanımlı değil");
        html.Should().NotContain("leaflet");

        var loader = await client.GetStringAsync("/js/google-maps.js");
        loader.Should().Contain("maps.googleapis.com/maps/api/js");
        loader.Should().Contain("loading=async");
        loader.Should().Contain("v=weekly");
        loader.Should().Contain("importLibrary(\"maps\")");
        loader.Should().Contain("importLibrary(\"marker\")");
        loader.Should().Contain("RenderingType.RASTER");
        loader.Should().Contain("panTo");
        loader.Should().NotContain("eval(");

        var viewport = await client.GetStringAsync("/js/map-viewport.js");
        viewport.Should().Contain("38.6191");
        viewport.Should().Contain("27.4289");
        viewport.Should().Contain("85.0511287798066");
        viewport.Should().Contain("pointToLatLng");
        viewport.Should().Contain("Math.pow(2, zoom)");
        viewport.Should().NotContain("eval(");
    }

    [Fact]
    public async Task District_map_reads_GOOGLE_MAPS_API_KEY_when_section_value_is_blank()
    {
        var previous = Environment.GetEnvironmentVariable("GOOGLE_MAPS_API_KEY");
        Environment.SetEnvironmentVariable("GOOGLE_MAPS_API_KEY", "\"env-maps-key\"");
        try
        {
            using var factory = CreateFactory(Guid.NewGuid().ToString(), mapsKey: "");
            await SeedDistrictAsync(factory.Services);
            var html = await factory.CreateClient().GetStringAsync("/teskilat");
            html.Should().Contain("data-api-key=\"env-maps-key\"");
            html.Should().NotContain("Google Haritalar anahtarı tanımlı değil");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GOOGLE_MAPS_API_KEY", previous);
        }
    }

    [Fact]
    public async Task Homepage_fills_empty_slots_and_genel_merkez_stays_parent_only()
    {
        var items = Enumerable.Range(1, 6)
            .Select(i => new ParentSiteItem(
                $"GM Haber {i}",
                "kısa özet",
                null,
                $"https://ulkuocaklari.org.tr/blog/i/haber-{i}",
                new DateOnly(2026, 11, i),
                ParentSiteItemKind.News))
            .Append(new ParentSiteItem(
                "Ayni Link",
                "kopya",
                null,
                "https://ulkuocaklari.org.tr/blog/i/elle",
                new DateOnly(2026, 11, 2),
                ParentSiteItemKind.News))
            .Append(new ParentSiteItem(
                "GM Turnuva",
                "final",
                null,
                "https://ulkuocaklari.org.tr/blog/i/turnuva",
                new DateOnly(2026, 11, 18),
                ParentSiteItemKind.Event))
            .Append(new ParentSiteItem(
                "GM Seminer",
                "seminer",
                null,
                "https://ulkuocaklari.org.tr/blog/i/seminer",
                new DateOnly(2026, 11, 19),
                ParentSiteItemKind.Event))
            .ToList();

        using var factory = CreateFactory(Guid.NewGuid().ToString(), feed: new StubParentSiteFeed(items));
        await SeedMixedContentAsync(factory.Services);

        var client = factory.CreateClient();
        var home = await client.GetStringAsync("/");
        home.Should().Contain("Manisa Yerel Haber");
        home.Should().Contain("GM Haber 1");
        home.Should().Contain("Ana sitede oku");
        home.Should().Contain("Manisa Yerel Etkinlik");
        home.Should().Contain("GM Turnuva");
        home.Should().NotContain("Ayni Link");
        home.Should().Contain("home-showcase");
        home.Should().NotContain("müsün?");
        home.Should().NotContain("cbu-home");

        var showcaseAt = home.IndexOf("home-showcase", StringComparison.Ordinal);
        var eventsHeading = home.IndexOf("Yaklaşan etkinlikler", StringComparison.Ordinal);
        showcaseAt.Should().BeGreaterThanOrEqualTo(0);
        eventsHeading.Should().BeGreaterThan(showcaseAt);
        var showcase = home[showcaseAt..eventsHeading];
        showcase.IndexOf("Manisa Yerel Haber", StringComparison.Ordinal)
            .Should().BeLessThan(showcase.IndexOf("Manisa Yerel Etkinlik", StringComparison.Ordinal));
        showcase.IndexOf("Manisa Yerel Etkinlik", StringComparison.Ordinal)
            .Should().BeLessThan(showcase.IndexOf("GM Haber 1", StringComparison.Ordinal));
        showcase.Should().Contain("Önceki slayt");
        showcase.Should().Contain("Sonraki slayt");
        showcase.Should().Contain("<svg");
        showcase.Should().NotContain(">Önceki<");
        showcase.Should().NotContain(">Sonraki<");
        showcase.Should().Contain("aria-roledescription=\"carousel\"");
        showcase.Should().NotContain("data-lenis-prevent-horizontal");
        var showcaseScript = await client.GetStringAsync("/js/home-showcase.js");
        showcaseScript.Should().Contain("prefers-reduced-motion: reduce");
        showcaseScript.Should().Contain("deltaY");
        showcaseScript.Should().Contain("6000");
        showcaseScript.Should().Contain("pointerenter");
        showcaseScript.Should().Contain("focusin");

        var newsHeading = home.IndexOf("<h2 class=\"h4 mb-0\">Haberler</h2>", StringComparison.Ordinal);
        var parentHeading = home.IndexOf("Genel Merkez'den", newsHeading, StringComparison.Ordinal);
        newsHeading.Should().BeGreaterThan(eventsHeading);
        parentHeading.Should().BeGreaterThan(newsHeading);
        var newsGrid = home[newsHeading..parentHeading];
        newsGrid.Should().Contain("GM Haber 1");
        newsGrid.Should().NotContain("GM Haber 5");

        var hub = await client.GetStringAsync("/genel-merkez");
        hub.Should().Contain("Elle Eklenen GM");
        hub.Should().Contain("GM Haber 1");
        hub.Should().Contain("GM Haber 6");
        hub.Should().Contain("GM Turnuva");
        hub.Should().Contain("Ana sitede oku");
        hub.Should().Contain("Ocak TV Ornek");
        hub.IndexOf("Elle Eklenen GM", StringComparison.Ordinal)
            .Should().BeLessThan(hub.IndexOf("GM Haber 1", StringComparison.Ordinal));
        hub.Should().NotContain("Ayni Link");
        hub.Should().NotContain("Manisa Yerel Haber");
        hub.Should().NotContain("Manisa Yerel Etkinlik");
        hub.Should().NotContain("Manisa Il Videosu");
    }

    [Fact]
    public async Task Empty_local_homepage_is_filled_from_the_parent_feed()
    {
        var items = new List<ParentSiteItem>
        {
            new("GM Haber 1", "özet", null, "https://ulkuocaklari.org.tr/blog/i/haber-1", new DateOnly(2026, 11, 1), ParentSiteItemKind.News),
            new("GM Turnuva", "final", null, "https://ulkuocaklari.org.tr/blog/i/turnuva", new DateOnly(2026, 11, 2), ParentSiteItemKind.Event),
        };

        using var factory = CreateFactory(Guid.NewGuid().ToString(), feed: new StubParentSiteFeed(items));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.SiteSettings.Add(new SiteSettings { SiteName = "Test" });
            await db.SaveChangesAsync();
        }

        var home = await factory.CreateClient().GetStringAsync("/");
        home.Should().Contain("GM Haber 1");
        home.Should().Contain("GM Turnuva");
        home.Should().Contain("Ana sitede oku");
        home.Should().NotContain("Yayınlanmış haber bulunmuyor.");
        home.Should().NotContain("Henüz yayınlanmış yaklaşan etkinlik yok.");
    }

    [Fact]
    public async Task Homepage_hero_is_local_photo_and_parent_cover_stays_in_the_events_list()
    {
        const string cover = "https://ulkuocaklari.org.tr/uploads/blog/turnuva.jpg";
        using var withCover = CreateFactory(Guid.NewGuid().ToString(), feed: new StubParentSiteFeed(
        [
            new("GM Turnuva", "final", cover, "https://ulkuocaklari.org.tr/blog/i/turnuva", new DateOnly(2026, 11, 2), ParentSiteItemKind.Event),
        ]));
        await SeedEmptySiteAsync(withCover.Services);
        var covered = await withCover.CreateClient().GetStringAsync("/");
        var hero = HeroHtml(covered);
        hero.Should().Contain("src=\"/images/hero-banner.jpg\"");
        hero.Should().Contain("Alparslan Türkeş, Mustafa Kemal Atatürk ve Devlet Bahçeli.");
        hero.Should().NotContain(cover);
        hero.Should().NotContain("home-hero-event");
        hero.Should().NotContain("src=\"/uploads/");

        var eventsAt = covered.IndexOf("Yaklaşan etkinlikler", StringComparison.Ordinal);
        eventsAt.Should().BeGreaterThan(hero.Length);
        covered.IndexOf(cover, eventsAt, StringComparison.Ordinal).Should().BeGreaterThan(eventsAt);

        using var withoutCover = CreateFactory(Guid.NewGuid().ToString(), feed: new StubParentSiteFeed(
        [
            new("GM Seminer", "seminer", null, "https://ulkuocaklari.org.tr/blog/i/seminer", new DateOnly(2026, 11, 3), ParentSiteItemKind.Event),
        ]));
        await SeedEmptySiteAsync(withoutCover.Services);
        var plain = await withoutCover.CreateClient().GetStringAsync("/");
        var plainHero = HeroHtml(plain);
        plainHero.Should().Contain("src=\"/images/hero-banner.jpg\"");
        plainHero.Should().NotContain("card-cover__placeholder");
        plainHero.Should().NotContain(cover);
        var plainEvents = plain.IndexOf("Yaklaşan etkinlikler", StringComparison.Ordinal);
        plainEvents.Should().BeGreaterThan(plainHero.Length);
        plain.IndexOf("görsel yok", plainEvents, StringComparison.Ordinal).Should().BeGreaterThan(plainEvents);
        plain.Should().NotContain("/uploads/");
    }

    private static string HeroHtml(string home)
    {
        var photo = home.IndexOf("/images/hero-banner.jpg", StringComparison.Ordinal);
        var end = home.IndexOf("home-showcase", StringComparison.Ordinal);
        if (end < 0)
        {
            end = home.IndexOf("Yaklaşan etkinlikler", StringComparison.Ordinal);
        }

        photo.Should().BeGreaterThanOrEqualTo(0);
        end.Should().BeGreaterThan(photo);
        return home[..end];
    }

    private static async Task SeedEmptySiteAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.SiteSettings.Add(new SiteSettings { SiteName = "Test" });
        await db.SaveChangesAsync();
    }

    private static WebApplicationFactory<Program> CreateFactory(string dbName, string? mapsKey = null, IParentSiteFeed? feed = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "tests");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", dbName);
            if (mapsKey is not null)
            {
                builder.UseSetting("GoogleMaps:ApiKey", mapsKey);
            }

            if (feed is not null)
            {
                builder.ConfigureTestServices(services => services.AddSingleton(feed));
            }
        });

    private static async Task SeedDistrictAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Districts.Add(new District
        {
            Name = "Yunusemre",
            Slug = "yunusemre",
            IsActive = true,
            Latitude = 38.62,
            Longitude = 27.42,
            Address = "Test adres",
        });
        await db.SaveChangesAsync();
    }

    private static async Task SeedMixedContentAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.SiteSettings.Add(new SiteSettings { SiteName = "Test" });
        db.NewsPosts.Add(new NewsPost
        {
            Title = "Manisa Yerel Haber",
            Slug = "manisa-yerel-haber",
            BodyHtml = "<p>yerel</p>",
            Summary = "yerel özet",
            Status = PublishStatus.Published,
            PublishedAtUtc = DateTime.UtcNow.AddHours(-2),
            Scope = NewsScope.Province,
        });
        db.Events.Add(new Event
        {
            Title = "Manisa Yerel Etkinlik",
            Slug = "manisa-yerel-etkinlik",
            BodyHtml = "<p>etkinlik</p>",
            Status = PublishStatus.Published,
            PublishedAtUtc = DateTime.UtcNow.AddHours(-2),
            StartsAtUtc = DateTime.UtcNow.AddDays(2),
        });
        db.ParentNewsLinks.Add(new ParentNewsLink
        {
            Title = "Elle Eklenen GM",
            Summary = "panel",
            ExternalUrl = "https://ulkuocaklari.org.tr/blog/i/elle",
            PublishedDate = new DateOnly(2026, 11, 1),
            IsActive = true,
            Order = 0,
        });
        db.Videos.Add(new Video
        {
            Title = "Ocak TV Ornek",
            YouTubeVideoId = "abcdefghijk",
            Source = VideoSource.OcakTV,
            PublishedDate = new DateOnly(2026, 11, 1),
        });
        db.Videos.Add(new Video
        {
            Title = "Manisa Il Videosu",
            YouTubeVideoId = "zzzzzzzzzzz",
            Source = VideoSource.Province,
            PublishedDate = new DateOnly(2026, 11, 1),
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Genel_merkez_hides_blocks_that_have_no_admin_or_parent_list()
    {
        using var factory = CreateFactory(Guid.NewGuid().ToString(), feed: new StubParentSiteFeed([]));
        await SeedEmptySiteAsync(factory.Services);
        var hub = await factory.CreateClient().GetStringAsync("/genel-merkez");

        hub.Should().NotContain("<h2 class=\"h4\">Projeler</h2>");
        hub.Should().NotContain("<h2 class=\"h4\">Dergiler</h2>");
        hub.Should().NotContain("<h2 class=\"h4\">OCAK TV</h2>");
        hub.Should().Contain("Genel Merkez haberleri");
    }

    [Fact]
    public async Task Genel_merkez_fills_magazines_and_ocak_tv_without_touching_the_homepage()
    {
        var extras = new ParentSiteHubExtras(
            [
                new ParentSiteMagazine(
                    "Mayıs 2026",
                    "https://ulkuocaklari.org.tr/uploads/dergiler/mayis.pdf",
                    "https://ulkuocaklari.org.tr/uploads/dergiler/mayis.jpg",
                    new DateOnly(2026, 5, 1)),
            ],
            [new ParentSiteVideo("Kurultay Filmi", "qwertyuiopa")],
            "https://ulkuocaklari.org.tr/video_galeri");

        using var factory = CreateFactory(Guid.NewGuid().ToString(), feed: new StubParentSiteFeed([], extras));
        await SeedEmptySiteAsync(factory.Services);
        var client = factory.CreateClient();
        var hub = WebUtility.HtmlDecode(await client.GetStringAsync("/genel-merkez"));
        var home = WebUtility.HtmlDecode(await client.GetStringAsync("/"));

        hub.Should().Contain("<h2 class=\"h4\">Dergiler</h2>");
        hub.Should().Contain("Mayıs 2026");
        hub.Should().Contain("https://ulkuocaklari.org.tr/uploads/dergiler/mayis.pdf");
        hub.Should().Contain("https://ulkuocaklari.org.tr/uploads/dergiler/mayis.jpg");
        hub.Should().Contain("parent-magazine-cover");
        home.Should().NotContain("parent-magazine-cover");
        hub.Should().Contain("<h2 class=\"h4\">OCAK TV</h2>");
        hub.Should().Contain("Kurultay Filmi");
        hub.Should().Contain("data-video-id=\"qwertyuiopa\"");
        hub.Should().Contain("https://ulkuocaklari.org.tr/video_galeri");
        hub.Should().NotContain("<h2 class=\"h4\">Projeler</h2>");
        home.Should().NotContain("Mayıs 2026");
        home.Should().NotContain("Kurultay Filmi");
        home.Should().NotContain("mayis.pdf");
    }

    [Fact]
    public async Task Genel_merkez_keeps_admin_rows_ahead_of_the_parent_list()
    {
        const string pdf = "https://ulkuocaklari.org.tr/uploads/dergiler/haziran.pdf";
        var extras = new ParentSiteHubExtras(
            [
                new ParentSiteMagazine("Haziran 2026", pdf, null, new DateOnly(2026, 6, 1)),
                new ParentSiteMagazine(
                    "Mayıs 2026",
                    "https://ulkuocaklari.org.tr/uploads/dergiler/mayis.pdf",
                    null,
                    new DateOnly(2026, 5, 1)),
            ],
            [
                new ParentSiteVideo("Aynı video", "abcdefghijk"),
                new ParentSiteVideo("Kurultay Filmi", "qwertyuiopa"),
            ],
            "https://ulkuocaklari.org.tr/video_galeri");

        using var factory = CreateFactory(Guid.NewGuid().ToString(), feed: new StubParentSiteFeed([], extras));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.SiteSettings.Add(new SiteSettings { SiteName = "Test" });
            db.ParentProjects.Add(new ParentProject
            {
                Name = "Bilgi Akını",
                ExternalUrl = "https://ulkuocaklari.org.tr/bilgiakini",
                IsActive = true,
            });
            db.MagazineIssues.Add(new MagazineIssue
            {
                Title = "Panel Dergisi",
                ExternalUrl = pdf,
                IssueDate = new DateOnly(2026, 6, 1),
                IsActive = true,
            });
            db.Videos.Add(new Video
            {
                Title = "Panel Video",
                YouTubeVideoId = "abcdefghijk",
                Source = VideoSource.OcakTV,
                PublishedDate = new DateOnly(2026, 11, 1),
            });
            db.Videos.Add(new Video
            {
                Title = "Manisa Il Videosu",
                YouTubeVideoId = "zzzzzzzzzzz",
                Source = VideoSource.Province,
                PublishedDate = new DateOnly(2026, 11, 1),
            });
            await db.SaveChangesAsync();
        }

        var hub = WebUtility.HtmlDecode(await factory.CreateClient().GetStringAsync("/genel-merkez"));

        hub.Should().Contain("<h2 class=\"h4\">Projeler</h2>");
        hub.Should().Contain("Bilgi Akını");
        hub.Should().NotContain("Haziran 2026");
        hub.IndexOf("Panel Dergisi", StringComparison.Ordinal)
            .Should().BeLessThan(hub.IndexOf("Mayıs 2026", StringComparison.Ordinal));
        hub.Should().NotContain("Aynı video");
        hub.IndexOf("Panel Video", StringComparison.Ordinal)
            .Should().BeLessThan(hub.IndexOf("Kurultay Filmi", StringComparison.Ordinal));
        hub.Should().NotContain("Manisa Il Videosu");
        hub.Should().Contain("href=\"/videolar\"");
        hub.Should().NotContain("https://ulkuocaklari.org.tr/video_galeri");
    }

    private sealed class StubParentSiteFeed(IReadOnlyList<ParentSiteItem> items, ParentSiteHubExtras? extras = null) : IParentSiteFeed
    {
        public Task<ParentSiteSnapshot> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ParentSiteSnapshot(items, "https://ulkuocaklari.org.tr/blog"));

        public Task<ParentSiteHubExtras> GetHubExtrasAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(extras ?? ParentSiteHubExtras.Empty);
    }
}
