using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class CooldownConfiguration : IEntityTypeConfiguration<CooldownEntity>
{
    public void Configure(EntityTypeBuilder<CooldownEntity> entity)
    {
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
    }
}
