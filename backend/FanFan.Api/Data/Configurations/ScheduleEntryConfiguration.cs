using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class ScheduleEntryConfiguration : IEntityTypeConfiguration<ScheduleEntryEntity>
{
    public void Configure(EntityTypeBuilder<ScheduleEntryEntity> entity)
    {
        entity.Property(x => x.Type).HasConversion<string>();
        // The migration defers SortOrder uniqueness until commit to allow swaps.
        entity.HasIndex(x => x.Number).IsUnique();
        entity.HasIndex(x => x.IsCurrent).IsUnique().HasFilter("\"IsCurrent\"");
        entity.ToTable(table =>
            table.HasCheckConstraint(
                "CK_ScheduleEntries_State",
                """
                ("Type" = 'Event' AND "DurationSeconds" > 0 AND NOT ("IsSkipped" AND "IsCurrent"))
                OR ("Type" = 'BlockStart' AND "DurationSeconds" = 0 AND "Number" IS NULL
                    AND "NominationTitle" IS NULL AND NOT "IsCurrent" AND NOT "IsSkipped")
                """
            )
        );
    }
}
