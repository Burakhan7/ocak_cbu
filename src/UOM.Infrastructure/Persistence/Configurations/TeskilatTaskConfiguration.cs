using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;
using UOM.Domain.Enums;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatTaskConfiguration : IEntityTypeConfiguration<TeskilatTask>
{
    public void Configure(EntityTypeBuilder<TeskilatTask> builder)
    {
        builder.ToTable("TeskilatTasks", table =>
        {
            table.HasCheckConstraint(
                "CK_TeskilatTasks_Progress",
                "[Progress] IN (0, 1, 2)");
            table.HasCheckConstraint(
                "CK_TeskilatTasks_PriorProgress",
                "[PriorProgress] IS NULL OR [PriorProgress] IN (0, 1)");
        });
        builder.ConfigureAuditFields();

        builder.Property(e => e.Title).HasMaxLength(200).IsRequired();
        builder.Property(e => e.Body).HasMaxLength(2000).IsRequired();
        builder.Property(e => e.DueOn).HasColumnType("date");
        builder.Property(e => e.Progress)
            .HasConversion<int>()
            .HasDefaultValue(TeskilatTaskProgress.Verildi)
            .IsRequired();
        builder.Property(e => e.PriorProgress)
            .HasConversion<int?>();
        builder.Property(e => e.Suspended)
            .HasDefaultValue(false)
            .IsRequired();

        builder.HasIndex(e => e.AssigneeAccountId);

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.AssigneeAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
