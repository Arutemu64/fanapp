using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class TicketConfiguration : IEntityTypeConfiguration<TicketEntity>
{
    public void Configure(EntityTypeBuilder<TicketEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_Tickets_Role",
                "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')"
            );
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Role).HasMaxLength(32).HasDefaultValue("visitor");
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

        entity
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.IssuedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
        entity
            .HasOne(x => x.UsedByUser)
            .WithOne(u => u.Ticket)
            .HasForeignKey<TicketEntity>(x => x.UsedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
        entity
            .HasOne(x => x.Batch)
            .WithMany(b => b.Tickets)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
