using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class RateLimitConfiguration : IEntityTypeConfiguration<RateLimitEntity>
{
    public void Configure(EntityTypeBuilder<RateLimitEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint("CK_RateLimits_Hits_NonNegative", "\"Hits\" >= 0");
        });
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
    }
}
