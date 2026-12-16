using UOM.Domain.Common;
using UOM.Domain.Enums;

namespace UOM.Domain.Entities;

public class TeskilatTask : BaseEntity
{
    public int AssigneeAccountId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    // Takvim günü. Saat yok; gecikme İstanbul'un bugününe göre hesaplanır.
    public DateOnly? DueOn { get; set; }

    public TeskilatTaskProgress Progress { get; set; } = TeskilatTaskProgress.Verildi;

    // Bitmeden önceki ilerleme. Arşivden dönüşte kullanılır; yoksa Verildi.
    public TeskilatTaskProgress? PriorProgress { get; set; }

    // Kablo panodan ayrılır. İlerleme Verildi veya Sürüyor olarak kalır.
    public bool Suspended { get; set; }
}
