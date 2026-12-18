using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class ParticipantConfiguration : IEntityTypeConfiguration<ParticipantEntity>
{
    public void Configure(EntityTypeBuilder<ParticipantEntity> entity)
    {
        // (NominationId, VotingNumber) uniqueness is deferred in the migration to allow swaps on sync.
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        entity
            .HasOne(x => x.Nomination)
            .WithMany(n => n.Participants)
            .HasForeignKey(x => x.NominationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
