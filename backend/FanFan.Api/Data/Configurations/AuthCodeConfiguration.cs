using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class AuthCodeConfiguration : IEntityTypeConfiguration<AuthCodeEntity>
{
    public void Configure(EntityTypeBuilder<AuthCodeEntity> entity)
    {
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
    }
}
