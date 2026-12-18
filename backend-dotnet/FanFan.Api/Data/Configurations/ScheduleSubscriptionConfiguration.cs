using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class ScheduleSubscriptionConfiguration
    : IEntityTypeConfiguration<ScheduleSubscriptionEntity>
{
    public void Configure(EntityTypeBuilder<ScheduleSubscriptionEntity> entity)
    {
        entity.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId);
        entity
            .HasOne<ScheduleChangeEntity>()
            .WithMany()
            .HasForeignKey(x => x.RemindedByChangeId)
            .OnDelete(DeleteBehavior.SetNull);
        entity.ToTable(table =>
            table.HasCheckConstraint(
                "CK_ScheduleSubscriptions_LeadMinutes",
                "\"LeadMinutes\" BETWEEN 1 AND 240"
            )
        );
    }
}
