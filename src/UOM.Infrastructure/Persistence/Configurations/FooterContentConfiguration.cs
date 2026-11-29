using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class FooterContentConfiguration : IEntityTypeConfiguration<FooterContent>
{
    public void Configure(EntityTypeBuilder<FooterContent> builder)
    {
        builder.ToTable("FooterContents");
        builder.ConfigureAuditFields();

        builder.Property(e => e.IntroText).HasMaxLength(400);
        builder.Property(e => e.Address).HasMaxLength(500);
        builder.Property(e => e.Phone).HasMaxLength(40);
        builder.Property(e => e.Email).HasMaxLength(200);
        builder.Property(e => e.XUrl).HasMaxLength(500);
        builder.Property(e => e.InstagramUrl).HasMaxLength(500);
        builder.Property(e => e.YouTubeUrl).HasMaxLength(500);
        builder.Property(e => e.FacebookUrl).HasMaxLength(500);
    }
}
