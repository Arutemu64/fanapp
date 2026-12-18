using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class TicketBatchConfiguration : IEntityTypeConfiguration<TicketBatchEntity>
{
    public void Configure(EntityTypeBuilder<TicketBatchEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_TicketBatches_Role",
                "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')"
            );
            table.HasCheckConstraint("CK_TicketBatches_Amount_Positive", "\"Amount\" > 0");
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Role).HasMaxLength(32);
        entity
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.IssuedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
