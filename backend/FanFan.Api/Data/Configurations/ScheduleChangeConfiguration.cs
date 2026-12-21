using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class ScheduleChangeConfiguration : IEntityTypeConfiguration<ScheduleChangeEntity>
{
    public void Configure(EntityTypeBuilder<ScheduleChangeEntity> entity)
    {
        entity.Property(x => x.Origin).HasConversion<string>();
        entity.Property(x => x.Type).HasConversion<string>();
        entity
            .HasOne(x => x.ChangedEvent)
            .WithMany()
            .HasForeignKey(x => x.ChangedEventId)
            .OnDelete(DeleteBehavior.Cascade);
        entity
            .HasOne(x => x.RelatedEntry)
            .WithMany()
            .HasForeignKey(x => x.RelatedEntryId)
            .OnDelete(DeleteBehavior.Cascade);
        entity
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
