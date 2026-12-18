using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatTaskSeenConfiguration : IEntityTypeConfiguration<TeskilatTaskSeen>
{
    public void Configure(EntityTypeBuilder<TeskilatTaskSeen> builder)
    {
        builder.ToTable("TeskilatTaskSeens");
        builder.ConfigureAuditFields();

        builder.Property(e => e.SeenAtUtc).IsRequired();

        builder.HasIndex(e => new { e.ViewerAccountId, e.TaskId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.ViewerAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TeskilatTask>()
            .WithMany()
            .HasForeignKey(e => e.TaskId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
