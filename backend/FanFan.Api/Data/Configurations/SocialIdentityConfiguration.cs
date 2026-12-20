using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class SocialIdentityConfiguration : IEntityTypeConfiguration<SocialIdentityEntity>
{
    public void Configure(EntityTypeBuilder<SocialIdentityEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_SocialIdentities_Provider",
                "\"Provider\" IN ('telegram', 'vk')"
            );
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Provider).HasMaxLength(32);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

        entity
            .HasOne(x => x.User)
            .WithMany(u => u.SocialIdentities)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
