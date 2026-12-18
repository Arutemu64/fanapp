using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class QuestAwardConfiguration : IEntityTypeConfiguration<QuestAwardEntity>
{
    public void Configure(EntityTypeBuilder<QuestAwardEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint("CK_QuestAwards_Amount_Positive", "\"Amount\" > 0");
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity
            .HasIndex(x => x.UserId)
            .HasDatabaseName("IX_QuestAwards_UserId_Active")
            .HasFilter("\"CancelledAt\" IS NULL");

        entity
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        entity
            .HasOne(x => x.Awarder)
            .WithMany()
            .HasForeignKey(x => x.AwardedBy)
            .OnDelete(DeleteBehavior.SetNull);
        entity
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.CancelledBy)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
