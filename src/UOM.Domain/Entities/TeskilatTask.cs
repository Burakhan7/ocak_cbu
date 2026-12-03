using UOM.Domain.Common;

namespace UOM.Domain.Entities;

public class TeskilatTask : BaseEntity
{
    public int AssigneeAccountId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;
}
