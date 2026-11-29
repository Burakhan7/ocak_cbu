namespace UOM.Application.Features.Public;

public enum ParentSiteItemKind
{
    News = 0,
    Event = 1,
}

public sealed record ParentSiteItem(
    string Title,
    string? Summary,
    string? ImageUrl,
    string ExternalUrl,
    DateOnly? PublishedDate,
    ParentSiteItemKind Kind);

public sealed record ParentSiteSnapshot(IReadOnlyList<ParentSiteItem> Items, string? SourceUrl)
{
    public static ParentSiteSnapshot Empty { get; } = new([], null);
}

public sealed record ParentSiteMagazine(
    string Title,
    string ExternalUrl,
    string? CoverUrl,
    DateOnly IssueDate);

public sealed record ParentSiteVideo(string Title, string YouTubeVideoId);

public sealed record ParentSiteHubExtras(
    IReadOnlyList<ParentSiteMagazine> Magazines,
    IReadOnlyList<ParentSiteVideo> Videos,
    string? VideoGalleryUrl)
{
    public static ParentSiteHubExtras Empty { get; } = new([], [], null);
}

public interface IParentSiteFeed
{
    Task<ParentSiteSnapshot> GetAsync(CancellationToken cancellationToken = default);

    Task<ParentSiteHubExtras> GetHubExtrasAsync(CancellationToken cancellationToken = default);
}
