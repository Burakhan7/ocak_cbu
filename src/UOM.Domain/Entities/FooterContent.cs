using UOM.Domain.Common;

namespace UOM.Domain.Entities;

/// <summary>
/// Public footer copy. Empty until an admin saves it. Site contact fields are not copied here.
/// </summary>
public class FooterContent : BaseEntity
{
    public string? IntroText { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? XUrl { get; set; }

    public string? InstagramUrl { get; set; }

    public string? YouTubeUrl { get; set; }

    public string? FacebookUrl { get; set; }
}
