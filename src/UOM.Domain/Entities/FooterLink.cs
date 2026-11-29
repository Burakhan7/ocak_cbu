using UOM.Domain.Common;

namespace UOM.Domain.Entities;

public class FooterLink : BaseEntity
{
    public string Label { get; set; } = string.Empty;

    public string Href { get; set; } = string.Empty;

    public int SortOrder { get; set; }
}
