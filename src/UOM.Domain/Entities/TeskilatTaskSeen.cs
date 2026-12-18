using UOM.Domain.Common;

namespace UOM.Domain.Entities;

// Bir hesabın bir görevi en son ne zaman açtığı. Bundan sonraki, başkasından gelen iletiler okunmamıştır.
public class TeskilatTaskSeen : BaseEntity
{
    public int ViewerAccountId { get; set; }

    public int TaskId { get; set; }

    public DateTime SeenAtUtc { get; set; }
}
