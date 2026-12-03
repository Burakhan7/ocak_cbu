using UOM.Domain.Common;

namespace UOM.Domain.Entities;

public class TeskilatCommunicationSetting : BaseEntity
{
    public bool ChildToChildEnabled { get; set; } = true;
}
