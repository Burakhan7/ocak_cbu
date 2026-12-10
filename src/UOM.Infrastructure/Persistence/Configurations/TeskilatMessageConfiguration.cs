using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UOM.Domain.Entities;

namespace UOM.Infrastructure.Persistence.Configurations;

public class TeskilatMessageConfiguration : IEntityTypeConfiguration<TeskilatMessage>
{
    public void Configure(EntityTypeBuilder<TeskilatMessage> builder)
    {
        builder.ToTable("TeskilatMessages");
        builder.ConfigureAuditFields();

        builder.Property(e => e.Body).HasMaxLength(2000).IsRequired();
        builder.Property(e => e.AttachmentKind).HasMaxLength(16);
        builder.Property(e => e.AttachmentPath).HasMaxLength(400);
        builder.Property(e => e.AttachmentFileName).HasMaxLength(260);
        builder.Property(e => e.AttachmentContentType).HasMaxLength(120);

        builder.HasIndex(e => e.ThreadId);

        builder.HasOne<TeskilatThread>()
            .WithMany()
            .HasForeignKey(e => e.ThreadId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TeskilatAccount>()
            .WithMany()
            .HasForeignKey(e => e.SenderAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
