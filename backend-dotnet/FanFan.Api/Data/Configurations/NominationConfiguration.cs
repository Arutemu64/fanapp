using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class NominationConfiguration : IEntityTypeConfiguration<NominationEntity>
{
    public void Configure(EntityTypeBuilder<NominationEntity> entity)
    {
        // Code and Title uniqueness are deferred in the migration so Cosplay2 replacements can swap names.
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.IsVotable).HasDefaultValue(false);
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
    }
}
