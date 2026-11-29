using UOM.Domain.Entities;

namespace UOM.Web.Areas.Admin.Models;

public sealed class FooterAdminPageModel
{
    public FooterContent Content { get; init; } = new();

    public IReadOnlyList<FooterLink> Links { get; init; } = [];
}
