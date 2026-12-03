using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatTaskConfiguration : IEntityTypeConfiguration<TeskilatTask>
{
    public void Configure(EntityTypeBuilder<TeskilatTask> builder)
    {
        builder.ToTable("TeskilatTasks");
        builder.ConfigureAuditFields();

        builder.Property(e => e.Title).HasMaxLength(200).IsRequired();
        builder.Property(e => e.Body).HasMaxLength(2000).IsRequired();

        builder.HasIndex(e => e.AssigneeAccountId);

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.AssigneeAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
