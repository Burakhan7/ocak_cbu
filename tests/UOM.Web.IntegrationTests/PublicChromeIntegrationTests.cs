using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using UOM.Domain.Entities;
using UOM.Infrastructure.Persistence;

namespace UOM.Web.IntegrationTests;

public class PublicChromeIntegrationTests
{
    [Fact]
    public async Task Public_pages_use_lenis_light_sepia_and_mcbu_after_teskilat()
    {
        using var factory = CreateFactory();
        await SeedSiteAsync(factory.Services);
        var client = factory.CreateClient();

        var news = await client.GetStringAsync("/haberler");
        var navStart = news.IndexOf("aria-label=\"Ana menü\"", StringComparison.Ordinal);
        navStart.Should().BeGreaterThanOrEqualTo(0);
        var navEnd = news.IndexOf("</nav>", navStart, StringComparison.Ordinal);
        var nav = news[navStart..navEnd];

        nav.Should().NotContain(">CBÜ<");
        var teskilat = nav.IndexOf(">Teşkilat<", StringComparison.Ordinal);
        var mcbu = nav.IndexOf(">MCBÜ<", StringComparison.Ordinal);
        var iletisim = nav.IndexOf(">İletişim<", StringComparison.Ordinal);
        teskilat.Should().BeGreaterThanOrEqualTo(0);
        mcbu.Should().BeGreaterThan(teskilat);
        iletisim.Should().BeGreaterThan(mcbu);
        var anchorStart = nav.LastIndexOf("<a", mcbu, StringComparison.Ordinal);
        nav[anchorStart..(mcbu + ">MCBÜ<".Length)].Should().Contain("href=\"/cbu\"");
        AnchorIsCurrent(nav, ">Haberler<").Should().BeTrue();
        AnchorIsCurrent(nav, ">Ana Sayfa<").Should().BeFalse();
        AnchorIsCurrent(nav, ">Teşkilat<").Should().BeFalse();

        news.Should().Contain("/lib/lenis/dist/lenis.min.js");
        news.Should().Contain("/lib/lenis/dist/lenis.css");
        news.Should().Contain("/js/smooth-scroll.js");
        news.Should().Contain("data-lenis-prevent-horizontal");
        news.Should().NotContain("home-page");

        var home = await client.GetStringAsync("/");
        home.Should().Contain("home-page");
        home.Should().Contain("/js/smooth-scroll.js");
        var homeNav = SliceNav(home);
        SliceLabels(homeNav).Should().Equal(SliceLabels(nav));
        AnchorIsCurrent(homeNav, ">Ana Sayfa<").Should().BeTrue();
        AnchorIsCurrent(homeNav, ">Haberler<").Should().BeFalse();

        var teskilatPage = await client.GetStringAsync("/teskilat");
        AnchorIsCurrent(SliceNav(teskilatPage), ">Teşkilat<").Should().BeTrue();
        var guide = await client.GetStringAsync("/cbu/rehber");
        AnchorIsCurrent(SliceNav(guide), ">MCBÜ<").Should().BeTrue();
        AnchorIsCurrent(SliceNav(guide), ">Teşkilat<").Should().BeFalse();

        var script = await client.GetStringAsync("/js/smooth-scroll.js");
        script.Should().Contain("prefers-reduced-motion: reduce");
        script.Should().Contain("public-site");
        script.Should().Contain("allowNestedScroll");
        script.Should().Contain("anchors: true");
        script.Should().Contain("clientWidth");
        script.Should().NotContain("unpkg.com");

        var css = await client.GetStringAsync("/css/site.css");
        css.Should().Contain("overflow-x: clip");
        css.Should().Contain("public-site:not(.home-page)");
        css.Should().Contain("100dvh");
        css.Should().Contain("backdrop-filter: none");
        var publicHeader = css.IndexOf("body.public-site .site-header", StringComparison.Ordinal);
        var headerRule = css[publicHeader..css.IndexOf('}', publicHeader)];
        headerRule.Should().Contain("backdrop-filter: none");
        headerRule.Should().NotContain("blur(");
        var tabbar = css.IndexOf("body.public-site:not(.home-page) .mobile-tabbar", StringComparison.Ordinal);
        var tabbarRule = css[tabbar..css.IndexOf('}', tabbar)];
        tabbarRule.Should().Contain("backdrop-filter: none");
        tabbarRule.Should().NotContain("blur(");
        css.Should().Contain("#fbf8f4");
        css.Should().Contain("#241c16");
        css.Should().Contain("body.public-site .site-header");
        css.Should().Contain("#1c1814");
        css.Should().Contain("#c4a574");
        css.Should().Contain("[aria-current=\"page\"]");
    }

    [Fact]
    public async Task Admin_login_stays_on_native_scroll()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var response = await client.GetAsync("/yonetim/hesap/giris");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync();
        html.Should().NotContain("lenis");
        html.Should().NotContain("smooth-scroll.js");
        html.Should().NotContain("public-site");
    }

    private static string SliceNav(string html)
    {
        var navStart = html.IndexOf("aria-label=\"Ana menü\"", StringComparison.Ordinal);
        navStart.Should().BeGreaterThanOrEqualTo(0);
        var navEnd = html.IndexOf("</nav>", navStart, StringComparison.Ordinal);
        return html[navStart..navEnd];
    }

    private static bool AnchorIsCurrent(string nav, string label)
    {
        var at = nav.IndexOf(label, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var anchorStart = nav.LastIndexOf("<a", at, StringComparison.Ordinal);
        return nav[anchorStart..at].Contains("aria-current=\"page\"", StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> SliceLabels(string nav)
    {
        var labels = new List<string>();
        var cursor = 0;
        while (true)
        {
            var open = nav.IndexOf("<a", cursor, StringComparison.Ordinal);
            if (open < 0)
            {
                break;
            }

            var contentStart = nav.IndexOf('>', open);
            var contentEnd = nav.IndexOf("</a>", contentStart, StringComparison.Ordinal);
            labels.Add(nav[(contentStart + 1)..contentEnd]);
            cursor = contentEnd + 4;
        }

        return labels;
    }

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "tests");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", Guid.NewGuid().ToString());
        });

    private static async Task SeedSiteAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.SiteSettings.Add(new SiteSettings { SiteName = "Test Site" });
        await db.SaveChangesAsync();
    }
}
