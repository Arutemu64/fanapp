using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class NotificationDeliveryConfiguration
    : IEntityTypeConfiguration<NotificationDeliveryEntity>
{
    public void Configure(EntityTypeBuilder<NotificationDeliveryEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_NotificationDeliveries_Attempts_NonNegative",
                "\"Attempts\" >= 0"
            );
            table.HasCheckConstraint(
                "CK_NotificationDeliveries_ValidLease",
                "(\"Status\" = 'Sending') = (\"Lease\" IS NOT NULL)"
            );
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Channel).HasConversion<string>().HasMaxLength(32);
        entity
            .Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .HasDefaultValue(DeliveryStatus.Pending);
        entity.Property(x => x.Attempts).HasDefaultValue(0);
        entity.Property(x => x.DueAt).HasDefaultValueSql("now()");
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        entity.HasIndex(x => x.DueAt).HasFilter("\"DueAt\" IS NOT NULL");

        entity
            .HasOne<NotificationEntity>()
            .WithMany()
            .HasForeignKey(x => x.NotificationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
