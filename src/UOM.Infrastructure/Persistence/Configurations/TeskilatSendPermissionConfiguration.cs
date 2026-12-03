using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatSendPermissionConfiguration : IEntityTypeConfiguration<TeskilatSendPermission>
{
    public void Configure(EntityTypeBuilder<TeskilatSendPermission> builder)
    {
        builder.ToTable("TeskilatSendPermissions", table => table.HasCheckConstraint(
            "CK_TeskilatSendPermissions_DistinctPair",
            "[FromAccountId] <> [ToAccountId]"));
        builder.ConfigureAuditFields();

        builder.Property(e => e.IsOpen).HasDefaultValue(true);

        builder.HasIndex(e => new { e.FromAccountId, e.ToAccountId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.FromAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.ToAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
