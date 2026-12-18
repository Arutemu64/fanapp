using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class UserConfiguration : IEntityTypeConfiguration<UserEntity>
{
    public void Configure(EntityTypeBuilder<UserEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_Users_Role",
                "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')"
            );
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.ReceiveAllAnnouncements).HasDefaultValue(false);
        entity.Property(x => x.ReceiveTelegramNotifications).HasDefaultValue(true);
        entity.Property(x => x.ReceiveVkNotifications).HasDefaultValue(false);
        entity.Property(x => x.Role).HasMaxLength(32).HasDefaultValue("visitor");
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

        entity.HasData(
            new UserEntity
            {
                Id = UserEntity.SystemUserId,
                Username = "system",
                HashedPassword = null,
                Email = null,
                AvatarSeed = "system",
                Number = 0,
                ReceiveAllAnnouncements = false,
                ReceiveTelegramNotifications = true,
                ReceiveVkNotifications = false,
                Role = "organizer",
                CreatedAt = AppSettingsEntity.SeedUpdatedAt,
                UpdatedAt = AppSettingsEntity.SeedUpdatedAt,
            },
            new UserEntity
            {
                Id = UserEntity.StageConsoleUserId,
                Username = "festengine-bot",
                HashedPassword = null,
                Email = null,
                AvatarSeed = "festengine",
                Number = 1,
                ReceiveAllAnnouncements = false,
                ReceiveTelegramNotifications = false,
                ReceiveVkNotifications = false,
                Role = "organizer",
                CreatedAt = AppSettingsEntity.SeedUpdatedAt,
                UpdatedAt = AppSettingsEntity.SeedUpdatedAt,
            }
        );
    }
}
