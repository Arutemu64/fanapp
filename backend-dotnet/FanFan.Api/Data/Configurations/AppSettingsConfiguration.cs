using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class AppSettingsConfiguration : IEntityTypeConfiguration<AppSettingsEntity>
{
    public void Configure(EntityTypeBuilder<AppSettingsEntity> entity)
    {
        entity.ToTable("app_settings", table =>
        {
            table.HasCheckConstraint("ck_app_settings_single_row", "id = 1");
            table.HasCheckConstraint(
                "ck_app_settings_festival_range",
                "festival_ends_at > festival_starts_at"
            );
            table.HasCheckConstraint(
                "ck_app_settings_voting_range",
                "(voting_starts_at IS NULL AND voting_ends_at IS NULL) OR "
                    + "(voting_starts_at IS NOT NULL AND voting_ends_at IS NOT NULL AND voting_ends_at > voting_starts_at)"
            );
            table.HasCheckConstraint(
                "ck_app_settings_quest_max_award",
                "quest_max_award >= 1 AND quest_max_award <= 10000"
            );
            table.HasCheckConstraint(
                "ck_app_settings_quest_cancel_window",
                "quest_cancel_window_minutes >= 0 AND quest_cancel_window_minutes <= 1440"
            );
            table.HasCheckConstraint(
                "ck_app_settings_schedule_changeover",
                "schedule_changeover_seconds >= 0"
            );
            table.HasCheckConstraint(
                "ck_app_settings_announcement_cooldown",
                "announcement_cooldown_seconds >= 0"
            );
        });

        entity.HasKey(x => x.Id);
        entity
            .Property(x => x.Id)
            .HasColumnName("id")
            .HasDefaultValue(AppSettingsEntity.SingletonId);
        entity
            .Property(x => x.FestivalStartsAt)
            .HasColumnName("festival_starts_at")
            .HasColumnType("timestamp with time zone");
        entity
            .Property(x => x.FestivalEndsAt)
            .HasColumnName("festival_ends_at")
            .HasColumnType("timestamp with time zone");
        entity
            .Property(x => x.VotingStartsAt)
            .HasColumnName("voting_starts_at")
            .HasColumnType("timestamp with time zone");
        entity
            .Property(x => x.VotingEndsAt)
            .HasColumnName("voting_ends_at")
            .HasColumnType("timestamp with time zone");
        entity.Property(x => x.QuestEnabled).HasColumnName("quest_enabled");
        entity.Property(x => x.QuestMaxAward).HasColumnName("quest_max_award");
        entity
            .Property(x => x.QuestCancelWindowMinutes)
            .HasColumnName("quest_cancel_window_minutes");
        entity
            .Property(x => x.ScheduleChangeoverSeconds)
            .HasColumnName("schedule_changeover_seconds");
        entity
            .Property(x => x.AnnouncementCooldownSeconds)
            .HasColumnName("announcement_cooldown_seconds");
        entity
            .Property(x => x.TcloudEventRolesJson)
            .HasColumnName("tcloud_event_roles")
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'{}'::jsonb");
        entity
            .Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone");

        entity.HasData(
            new AppSettingsEntity
            {
                Id = AppSettingsEntity.SingletonId,
                FestivalStartsAt = AppSettingsEntity.DefaultFestivalStartsAt.ToUniversalTime(),
                FestivalEndsAt = AppSettingsEntity.DefaultFestivalEndsAt.ToUniversalTime(),
                VotingStartsAt = null,
                VotingEndsAt = null,
                QuestEnabled = false,
                QuestMaxAward = 100,
                QuestCancelWindowMinutes = 15,
                ScheduleChangeoverSeconds = 30,
                AnnouncementCooldownSeconds = 10,
                TcloudEventRolesJson = "{}",
                UpdatedAt = AppSettingsEntity.SeedUpdatedAt,
            }
        );
    }
}
