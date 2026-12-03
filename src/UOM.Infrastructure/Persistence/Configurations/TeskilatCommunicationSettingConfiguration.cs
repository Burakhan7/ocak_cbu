using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatCommunicationSettingConfiguration : IEntityTypeConfiguration<TeskilatCommunicationSetting>
{
    public void Configure(EntityTypeBuilder<TeskilatCommunicationSetting> builder)
    {
        builder.ToTable("TeskilatCommunicationSettings");
        builder.ConfigureAuditFields();
        builder.Property(e => e.ChildToChildEnabled).HasDefaultValue(true);
    }
}
