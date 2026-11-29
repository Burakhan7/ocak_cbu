using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using UOM.Application.Features.Public;
using UOM.Application.Features.Public.Models;
using UOM.Domain.Entities;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Features.Public;

public sealed class PublicFooterService(AppDbContext db, IMemoryCache cache) : IPublicFooterService
{
    internal const string CacheKey = PublicCacheKeys.Footer;

    public async Task<PublicFooterDto> GetAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(CacheKey, out PublicFooterDto? cached) && cached is not null)
        {
            return cached;
        }

        var row = await db.FooterContents
            .AsNoTracking()
            .OrderBy(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var links = await db.FooterLinks
            .AsNoTracking()
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);
        var dto = Map(row, links);
        cache.Set(CacheKey, dto, TimeSpan.FromMinutes(5));
        return dto;
    }

    internal static PublicFooterDto Map(FooterContent? row, IReadOnlyList<FooterLink> links)
    {
        var socials = new List<PublicFooterSocialDto>();
        AddSocial(socials, "X", row?.XUrl);
        AddSocial(socials, "Instagram", row?.InstagramUrl);
        AddSocial(socials, "YouTube", row?.YouTubeUrl);
        AddSocial(socials, "Facebook", row?.FacebookUrl);

        var linkDtos = new List<PublicFooterLinkDto>();
        foreach (var link in links)
        {
            var label = FooterHref.Clean(link.Label);
            if (label is null || !FooterHref.TryAccept(link.Href, out var href, out _) || href is null)
            {
                continue;
            }

            if (!FooterHref.IsInternal(href) && !FooterHref.IsHttp(href))
            {
                continue;
            }

            linkDtos.Add(new PublicFooterLinkDto(label, href, FooterHref.IsHttp(href)));
        }

        var email = FooterHref.Clean(row?.Email);
        if (email is not null && !FooterHref.IsEmail(email))
        {
            email = null;
        }

        var phone = FooterHref.Clean(row?.Phone);
        return new PublicFooterDto
        {
            IntroText = FooterHref.Clean(row?.IntroText),
            Address = FooterHref.Clean(row?.Address),
            Phone = phone,
            Email = email,
            PhoneHref = FooterHref.PhoneHref(phone),
            EmailHref = FooterHref.EmailHref(email),
            Links = linkDtos,
            SocialLinks = socials,
        };
    }

    private static void AddSocial(List<PublicFooterSocialDto> socials, string label, string? url)
    {
        if (!FooterHref.TryAccept(url, out var href, out _) || href is null || !FooterHref.IsHttp(href))
        {
            return;
        }

        socials.Add(new PublicFooterSocialDto(label, href));
    }
}
