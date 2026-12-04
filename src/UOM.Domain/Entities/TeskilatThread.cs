using UOM.Domain.Common;

namespace UOM.Domain.Entities;

public class TeskilatThread : BaseEntity
{
    public int LowAccountId { get; set; }

    public int HighAccountId { get; set; }

    public int? TaskId { get; set; }
}
