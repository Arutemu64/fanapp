using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class VoteConfiguration : IEntityTypeConfiguration<VoteEntity>
{
    public void Configure(EntityTypeBuilder<VoteEntity> entity)
    {
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        entity
            .HasOne<NominationEntity>()
            .WithMany()
            .HasForeignKey(x => x.NominationId)
            .OnDelete(DeleteBehavior.Cascade);
        entity
            .HasOne<ParticipantEntity>()
            .WithMany()
            .HasForeignKey(x => new { x.ParticipantId, x.NominationId })
            .HasPrincipalKey(p => new { p.Id, p.NominationId })
            .HasConstraintName("FK_Votes_Participant_Nomination")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
