using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class SyncRunConfiguration : IEntityTypeConfiguration<SyncRunEntity>
{
    public void Configure(EntityTypeBuilder<SyncRunEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_SyncRuns_ValidTimeRange",
                "\"FinishedAt\" IS NULL OR \"StartedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\""
            );
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Source).HasConversion<string>().HasMaxLength(32);
        entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        entity.Property(x => x.Trigger).HasConversion<string>().HasMaxLength(32);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        entity.HasIndex(x => x.Source).IsUnique().HasFilter("\"FinishedAt\" IS NULL");

        entity
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.ByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
