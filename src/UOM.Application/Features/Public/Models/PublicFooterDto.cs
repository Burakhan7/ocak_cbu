namespace UOM.Application.Features.Public.Models;

public sealed class PublicFooterDto
{
    public static PublicFooterDto Empty { get; } = new();

    public string? IntroText { get; init; }

    public string? Address { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? PhoneHref { get; init; }

    public string? EmailHref { get; init; }

    public IReadOnlyList<PublicFooterLinkDto> Links { get; init; } = [];

    public IReadOnlyList<PublicFooterSocialDto> SocialLinks { get; init; } = [];

    public bool HasContact =>
        !string.IsNullOrWhiteSpace(Address)
        || !string.IsNullOrWhiteSpace(Phone)
        || !string.IsNullOrWhiteSpace(Email)
        || SocialLinks.Count > 0;

    public bool HasVisibleContent =>
        !string.IsNullOrWhiteSpace(IntroText) || Links.Count > 0 || HasContact;
}

public sealed record PublicFooterLinkDto(string Label, string Href, bool External);

public sealed record PublicFooterSocialDto(string Label, string Href);
