using FanFan.Api.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class UserPermissionConfiguration : IEntityTypeConfiguration<UserPermissionEntity>
{
    public void Configure(EntityTypeBuilder<UserPermissionEntity> entity)
    {
        var quotedPermissions = string.Join(", ", Permissions.AllWireValues.Select(p => $"'{p}'"));

        entity.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_UserPermissions_Permission",
                $"\"Permission\" IN ({quotedPermissions})"
            );
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Permission).HasMaxLength(64);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

        entity
            .HasOne(x => x.User)
            .WithMany(u => u.Permissions)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasData(
            new UserPermissionEntity
            {
                Id = UserEntity.StageConsolePermissionId,
                UserId = UserEntity.StageConsoleUserId,
                Permission = Permissions.ScheduleManage,
                CreatedAt = AppSettingsEntity.SeedUpdatedAt,
            }
        );
    }
}
