using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class FooterLinkConfiguration : IEntityTypeConfiguration<FooterLink>
{
    public void Configure(EntityTypeBuilder<FooterLink> builder)
    {
        builder.ToTable("FooterLinks");
        builder.ConfigureAuditFields();

        builder.Property(e => e.Label).HasMaxLength(120).IsRequired();
        builder.Property(e => e.Href).HasMaxLength(500).IsRequired();
    }
}
