using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using UOM.Application.Abstractions;
using UOM.Domain.Entities;
using UOM.Infrastructure.Features.Admin;
using UOM.Infrastructure.Features.Public;
using UOM.Infrastructure.Identity;
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Time;

namespace UOM.Application.Tests.Features.Admin;

public class FooterAdminServiceTests
{
    [Fact]
    public async Task Public_footer_stays_empty_when_site_settings_already_have_contact_fields()
    {
        await using var db = CreateDb();
        db.SiteSettings.Add(new SiteSettings
        {
            Address = "Saklı Sokak No 9",
            Phone = "02360000000",
            Email = "sakli@ornek.com",
            SocialLinks = """{"x":"https://x.com/eski"}""",
        });
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var footer = new PublicFooterService(db, cache);
        var dto = await footer.GetAsync();

        dto.HasVisibleContent.Should().BeFalse();
        dto.Address.Should().BeNull();
        dto.Phone.Should().BeNull();
        dto.Email.Should().BeNull();
        dto.SocialLinks.Should().BeEmpty();
        dto.Links.Should().BeEmpty();
    }

    [Fact]
    public async Task Save_omits_blank_fields_and_keeps_only_valid_social_links()
    {
        await using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var admin = new FooterAdminService(db, new NullAudit(), cache);
        var footer = new PublicFooterService(db, cache);

        var saved = await admin.SaveContentAsync(new FooterContent
        {
            IntroText = "  Kısa tanıtım  ",
            Address = "   ",
            Phone = "0236 111 22 33",
            Email = "  ",
            XUrl = " https://x.com/uom ",
            InstagramUrl = " ",
            YouTubeUrl = "/haberler",
            FacebookUrl = "javascript:alert(1)",
        });

        saved.Succeeded.Should().BeFalse();

        saved = await admin.SaveContentAsync(new FooterContent
        {
            IntroText = "  Kısa tanıtım  ",
            Address = "   ",
            Phone = "0236 111 22 33",
            XUrl = " https://x.com/uom ",
        });
        saved.Succeeded.Should().BeTrue();

        var dto = await footer.GetAsync();
        dto.IntroText.Should().Be("Kısa tanıtım");
        dto.Address.Should().BeNull();
        dto.Email.Should().BeNull();
        dto.Phone.Should().Be("0236 111 22 33");
        dto.PhoneHref.Should().Be("tel:02361112233");
        dto.SocialLinks.Should().ContainSingle(s => s.Label == "X" && s.Href == "https://x.com/uom");
        dto.HasContact.Should().BeTrue();
    }

    [Fact]
    public async Task Quick_links_accept_internal_paths_and_soft_delete()
    {
        await using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var admin = new FooterAdminService(db, new NullAudit(), cache);
        var footer = new PublicFooterService(db, cache);

        var bad = await admin.SaveLinkAsync(new FooterLink { Label = "Kötü", Href = "javascript:alert(1)" });
        bad.Succeeded.Should().BeFalse();

        var local = await admin.SaveLinkAsync(new FooterLink { Label = "Haberler", Href = "/haberler", SortOrder = 2 });
        var external = await admin.SaveLinkAsync(new FooterLink { Label = "Dış", Href = "https://example.com/dis", SortOrder = 1 });
        local.Succeeded.Should().BeTrue();
        external.Succeeded.Should().BeTrue();

        var dto = await footer.GetAsync();
        dto.Links.Select(l => l.Label).Should().Equal("Dış", "Haberler");
        dto.Links[0].External.Should().BeTrue();
        dto.Links[1].External.Should().BeFalse();

        var deleted = await admin.DeleteLinkAsync(local.Value!.Id);
        deleted.Succeeded.Should().BeTrue();

        dto = await footer.GetAsync();
        dto.Links.Should().ContainSingle(l => l.Label == "Dış");

        var hidden = await db.FooterLinks.IgnoreQueryFilters().SingleAsync(l => l.Label == "Haberler");
        hidden.IsDeleted.Should().BeTrue();
    }

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options, new SystemClock(), new NullAuditUserProvider());
    }

    private sealed class NullAudit : IAuditLogger
    {
        public Task LogAsync(
            string action,
            string entityName,
            int? entityId,
            object? changes = null,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
