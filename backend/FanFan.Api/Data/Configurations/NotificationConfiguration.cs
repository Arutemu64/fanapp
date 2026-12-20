using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<NotificationEntity>
{
    public void Configure(EntityTypeBuilder<NotificationEntity> entity)
    {
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        entity.HasIndex(x => new { x.UserId, x.CreatedAt }).IsDescending(false, true);

        entity
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        entity
            .HasOne<MailingEntity>()
            .WithMany()
            .HasForeignKey(x => x.MailingId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
