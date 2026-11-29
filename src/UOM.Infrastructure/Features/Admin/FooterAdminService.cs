using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using UOM.Application.Abstractions;
using UOM.Application.Common;
using UOM.Domain.Entities;
using UOM.Infrastructure.Features.Public;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Features.Admin;

public sealed class FooterAdminService(AppDbContext db, IAuditLogger auditLogger, IMemoryCache cache)
{
    public async Task<FooterContent> GetContentAsync(CancellationToken cancellationToken = default) =>
        await db.FooterContents.OrderBy(c => c.Id).FirstOrDefaultAsync(cancellationToken) ?? new FooterContent();

    public Task<List<FooterLink>> ListLinksAsync(CancellationToken cancellationToken = default) =>
        db.FooterLinks.OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);

    public Task<FooterLink?> GetLinkAsync(int id, CancellationToken cancellationToken = default) =>
        db.FooterLinks.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

    public async Task<int> NextSortOrderAsync(CancellationToken cancellationToken = default)
    {
        var max = await db.FooterLinks.MaxAsync(l => (int?)l.SortOrder, cancellationToken);
        return (max ?? 0) + 1;
    }

    public async Task<Result<FooterContent>> SaveContentAsync(FooterContent model, CancellationToken cancellationToken = default)
    {
        var intro = FooterHref.Clean(model.IntroText);
        if (intro is not null && intro.Length > FooterHref.IntroMax)
        {
            return Result<FooterContent>.Fail("Kısa tanıtım metni en fazla 400 karakter olabilir.");
        }

        var address = FooterHref.Clean(model.Address);
        if (address is not null && address.Length > FooterHref.AddressMax)
        {
            return Result<FooterContent>.Fail("Adres en fazla 500 karakter olabilir.");
        }

        var phone = FooterHref.Clean(model.Phone);
        if (phone is not null && phone.Length > FooterHref.PhoneMax)
        {
            return Result<FooterContent>.Fail("Telefon en fazla 40 karakter olabilir.");
        }

        var email = FooterHref.Clean(model.Email);
        if (email is not null && !FooterHref.IsEmail(email))
        {
            return Result<FooterContent>.Fail("E-posta adresi geçersiz.");
        }

        if (!TrySocial(model.XUrl, "X", out var xUrl, out var socialError)
            || !TrySocial(model.InstagramUrl, "Instagram", out var instagramUrl, out socialError)
            || !TrySocial(model.YouTubeUrl, "YouTube", out var youTubeUrl, out socialError)
            || !TrySocial(model.FacebookUrl, "Facebook", out var facebookUrl, out socialError))
        {
            return Result<FooterContent>.Fail(socialError);
        }

        var existing = await db.FooterContents.OrderBy(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        var isCreate = existing is null;
        if (existing is null)
        {
            existing = new FooterContent();
            db.FooterContents.Add(existing);
        }

        existing.IntroText = intro;
        existing.Address = address;
        existing.Phone = phone;
        existing.Email = email;
        existing.XUrl = xUrl;
        existing.InstagramUrl = instagramUrl;
        existing.YouTubeUrl = youTubeUrl;
        existing.FacebookUrl = facebookUrl;

        await db.SaveChangesAsync(cancellationToken);
        cache.Remove(PublicFooterService.CacheKey);
        await auditLogger.LogAsync(isCreate ? "Create" : "Update", nameof(FooterContent), existing.Id, null, cancellationToken);
        return Result<FooterContent>.Ok(existing);
    }

    public async Task<Result<FooterLink>> SaveLinkAsync(FooterLink model, CancellationToken cancellationToken = default)
    {
        var label = FooterHref.Clean(model.Label);
        if (label is null)
        {
            return Result<FooterLink>.Fail("Etiket zorunludur.");
        }

        if (label.Length > FooterHref.LabelMax)
        {
            return Result<FooterLink>.Fail("Etiket en fazla 120 karakter olabilir.");
        }

        if (FooterHref.Clean(model.Href) is null)
        {
            return Result<FooterLink>.Fail("Adres zorunludur.");
        }

        if (!FooterHref.TryAccept(model.Href, out var href, out var hrefError) || href is null)
        {
            return Result<FooterLink>.Fail(hrefError ?? "Adres site içi bir yol (/haberler) veya http(s) bağlantısı olmalıdır.");
        }

        var isCreate = model.Id == 0;
        FooterLink saved;
        if (isCreate)
        {
            saved = new FooterLink
            {
                Label = label,
                Href = href,
                SortOrder = model.SortOrder,
            };
            db.FooterLinks.Add(saved);
        }
        else
        {
            var existing = await db.FooterLinks.FirstOrDefaultAsync(l => l.Id == model.Id, cancellationToken);
            if (existing is null)
            {
                return Result<FooterLink>.Fail("Bağlantı bulunamadı.");
            }

            existing.Label = label;
            existing.Href = href;
            existing.SortOrder = model.SortOrder;
            saved = existing;
        }

        await db.SaveChangesAsync(cancellationToken);
        cache.Remove(PublicFooterService.CacheKey);
        await auditLogger.LogAsync(isCreate ? "Create" : "Update", nameof(FooterLink), saved.Id, new { saved.Label, saved.Href }, cancellationToken);
        return Result<FooterLink>.Ok(saved);
    }

    public async Task<Result> DeleteLinkAsync(int id, CancellationToken cancellationToken = default)
    {
        var result = await AdminSoftDelete.DeleteAsync<FooterLink>(db, auditLogger, id, "Bağlantı bulunamadı.", cancellationToken);
        if (result.Succeeded)
        {
            cache.Remove(PublicFooterService.CacheKey);
        }

        return result;
    }

    private static bool TrySocial(string? value, string label, out string? href, out string error)
    {
        error = string.Empty;
        if (!FooterHref.TryAccept(value, out href, out _))
        {
            error = $"{label} adresi http veya https ile başlamalıdır.";
            return false;
        }

        if (href is not null && !FooterHref.IsHttp(href))
        {
            error = $"{label} adresi http veya https ile başlamalıdır.";
            href = null;
            return false;
        }

        return true;
    }
}
