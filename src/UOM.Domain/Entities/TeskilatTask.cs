using UOM.Domain.Common;
using UOM.Domain.Enums;

namespace UOM.Domain.Entities;

public class TeskilatTask : BaseEntity
{
    public int AssigneeAccountId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public TeskilatTaskProgress Progress { get; set; } = TeskilatTaskProgress.Verildi;
}
