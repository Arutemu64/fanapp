using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class DataProtectionKeyConfiguration
    : IEntityTypeConfiguration<DataProtectionKeyEntity>
{
    public void Configure(EntityTypeBuilder<DataProtectionKeyEntity> entity)
    {
        entity.Property(x => x.Id).UseIdentityByDefaultColumn();
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
    }
}
