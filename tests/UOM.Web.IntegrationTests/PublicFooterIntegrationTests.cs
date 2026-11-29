using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using UOM.Domain.Entities;
using UOM.Infrastructure.Persistence;

namespace UOM.Web.IntegrationTests;

public class PublicFooterIntegrationTests
{
    [Fact]
    public async Task Footer_is_empty_until_admin_saves_and_does_not_copy_site_contact()
    {
        using var factory = CreateFactory();
        await SeedAsync(factory.Services, db =>
        {
            db.SiteSettings.Add(new SiteSettings
            {
                SiteName = "Test Site",
                Address = "Saklı Sokak No 9",
                Phone = "02360000000",
                Email = "sakli@ornek.com",
            });
        });

        var client = factory.CreateClient();
        var html = await client.GetStringAsync("/haberler");
        var footer = SliceFooter(html);
        footer.Should().Contain("site-footer");
        footer.Should().Contain("site-footer--quiet");
        footer.Should().NotContain("Saklı Sokak");
        footer.Should().NotContain("02360000000");
        footer.Should().NotContain("sakli@ornek.com");
        footer.Should().NotContain("Hızlı erişim");
        footer.Should().NotContain("İletişim");
        footer.Should().NotContain("ulkuocaklari.org.tr");
        footer.Should().NotContain("Ülkü Ocakları Eğitim ve Kültür Vakfı");
    }

    [Fact]
    public async Task Footer_renders_only_saved_fields_in_separate_groups()
    {
        using var factory = CreateFactory();
        await SeedAsync(factory.Services, db =>
        {
            db.SiteSettings.Add(new SiteSettings
            {
                Address = "Saklı Sokak No 9",
                Phone = "02360000000",
            });
            db.FooterContents.Add(new FooterContent
            {
                IntroText = "Manisa ocağına bekleriz",
                Phone = "0236 111 22 33",
                InstagramUrl = "https://instagram.com/uom",
            });
            db.FooterLinks.Add(new FooterLink { Label = "Haberler", Href = "/haberler", SortOrder = 1 });
            db.FooterLinks.Add(new FooterLink { Label = "Dış site", Href = "https://example.com/dis", SortOrder = 2 });
        });

        var client = factory.CreateClient();
        var footer = SliceFooter(await client.GetStringAsync("/"));
        footer.Should().Contain("Manisa ocağına bekleriz");
        footer.Should().Contain("0236 111 22 33");
        footer.Should().Contain("href=\"tel:02361112233\"");
        footer.Should().Contain("Hızlı erişim");
        footer.Should().Contain("İletişim");
        footer.Should().Contain("href=\"/haberler\"");
        footer.Should().Contain("href=\"https://example.com/dis\"");
        footer.Should().Contain("href=\"https://instagram.com/uom\"");
        footer.Should().Contain(">Instagram<");
        footer.Should().NotContain("Saklı Sokak");
        footer.Should().NotContain("02360000000");
        footer.Should().NotContain(">X<");
        footer.Should().NotContain("YouTube");
        footer.Should().NotContain("Facebook");
        footer.Should().NotContain("mailto:");

        var quick = footer.IndexOf("Hızlı erişim", StringComparison.Ordinal);
        var contact = footer.IndexOf("İletişim", StringComparison.Ordinal);
        var instagram = footer.IndexOf(">Instagram<", StringComparison.Ordinal);
        quick.Should().BeGreaterThanOrEqualTo(0);
        contact.Should().BeGreaterThan(quick);
        instagram.Should().BeGreaterThan(contact);

        var internalLink = footer.IndexOf("<a href=\"/haberler\"", StringComparison.Ordinal);
        var internalEnd = footer.IndexOf('>', internalLink);
        footer[internalLink..internalEnd].Should().NotContain("target=");
        footer.Should().Contain("target=\"_blank\"");
    }

    [Fact]
    public async Task Footer_admin_requires_sign_in()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync("/yonetim/footer");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Contain("/yonetim/hesap/giris");
    }

    private static string SliceFooter(string html)
    {
        var start = html.IndexOf("<footer class=\"site-footer", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        var end = html.IndexOf("</footer>", start, StringComparison.Ordinal);
        return WebUtility.HtmlDecode(html[start..(end + "</footer>".Length)]);
    }

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "tests");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", Guid.NewGuid().ToString());
        });

    private static async Task SeedAsync(IServiceProvider services, Action<AppDbContext> seed)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        seed(db);
        await db.SaveChangesAsync();
    }
}
