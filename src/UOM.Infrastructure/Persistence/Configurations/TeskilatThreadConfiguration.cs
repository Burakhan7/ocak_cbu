using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatThreadConfiguration : IEntityTypeConfiguration<TeskilatThread>
{
    public void Configure(EntityTypeBuilder<TeskilatThread> builder)
    {
        builder.ToTable("TeskilatThreads", table => table.HasCheckConstraint(
            "CK_TeskilatThreads_OrderedPair",
            "[LowAccountId] < [HighAccountId]"));
        builder.ConfigureAuditFields();

        builder.HasIndex(e => new { e.LowAccountId, e.HighAccountId })
            .IsUnique()
            .HasFilter("[TaskId] IS NULL AND [IsDeleted] = 0");

        builder.HasIndex(e => e.TaskId)
            .IsUnique()
            .HasFilter("[TaskId] IS NOT NULL AND [IsDeleted] = 0");

        builder.HasOne<TeskilatTask>()
            .WithMany()
            .HasForeignKey(e => e.TaskId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.LowAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.HighAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
