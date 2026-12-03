using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatAccountConfiguration : IEntityTypeConfiguration<TeskilatAccount>
{
    public void Configure(EntityTypeBuilder<TeskilatAccount> builder)
    {
        builder.ToTable("TeskilatAccounts", table => table.HasCheckConstraint(
            "CK_TeskilatAccounts_Rank",
            "[Rank] IN (N'Parent', N'Child')"));
        builder.ConfigureAuditFields();

        builder.Property(e => e.Name).HasMaxLength(200).IsRequired();
        builder.Property(e => e.NormalizedName).HasMaxLength(200).IsRequired();
        builder.Property(e => e.PasswordHash).HasMaxLength(500).IsRequired();
        builder.Property(e => e.Rank)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(e => e.IsActive).HasDefaultValue(true);

        builder.HasIndex(e => e.NormalizedName)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");

        builder.HasIndex(e => e.DistrictId)
            .IsUnique()
            .HasFilter("[DistrictId] IS NOT NULL AND [IsDeleted] = 0");

        builder.HasOne<District>()
            .WithMany()
            .HasForeignKey(e => e.DistrictId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
