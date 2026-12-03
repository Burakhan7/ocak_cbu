using UOM.Domain.Common;

namespace UOM.Domain.Entities;

public class TeskilatSendPermission : BaseEntity
{
    public int FromAccountId { get; set; }

    public int ToAccountId { get; set; }

    public bool IsOpen { get; set; } = true;
}
