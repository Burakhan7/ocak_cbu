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

        news.Should().Contain("/lib/lenis/dist/lenis.min.js");
        news.Should().Contain("/lib/lenis/dist/lenis.css");
        news.Should().Contain("/js/smooth-scroll.js");
        news.Should().Contain("data-lenis-prevent-horizontal");
        news.Should().NotContain("home-page");

        var home = await client.GetStringAsync("/");
        home.Should().Contain("home-page");
        home.Should().Contain("/js/smooth-scroll.js");

        var script = await client.GetStringAsync("/js/smooth-scroll.js");
        script.Should().Contain("prefers-reduced-motion: reduce");
        script.Should().Contain("public-site");
        script.Should().Contain("allowNestedScroll");
        script.Should().Contain("anchors: true");
        script.Should().NotContain("unpkg.com");

        var css = await client.GetStringAsync("/css/site.css");
        css.Should().Contain("overflow-x: clip");
        css.Should().Contain("public-site:not(.home-page)");
        css.Should().Contain("backdrop-filter: none");
        css.Should().NotContain("backdrop-filter: blur");
        css.Should().Contain("#fbf8f4");
        css.Should().Contain("#241c16");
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
