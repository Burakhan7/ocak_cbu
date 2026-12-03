using UOM.Domain.Common;

namespace UOM.Domain.Entities;

public class TeskilatMessage : BaseEntity
{
    public int ThreadId { get; set; }

    public int SenderAccountId { get; set; }

    public string Body { get; set; } = string.Empty;
}
