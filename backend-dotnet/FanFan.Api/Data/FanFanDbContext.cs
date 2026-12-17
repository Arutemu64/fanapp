using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FanFan.Api.Data;

public sealed class FanFanDbContext(DbContextOptions<FanFanDbContext> options) : DbContext(options)
{
    public DbSet<AppSettingsEntity> AppSettings => Set<AppSettingsEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var accounts = modelBuilder.Entity<Account>();
        accounts.Property(x => x.Number).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 100000, maxValue: 999999);
        accounts.Property(x => x.UsernameKey).HasComputedColumnSql("lower(\"Username\")", stored: true);
        modelBuilder.Entity<LoginSession>();
        modelBuilder.Entity<EmailCode>();
        modelBuilder.Entity<Challenge>();
        modelBuilder.Entity<AppSettingsEntity>(entity =>
        {
            entity.ToTable("app_settings", table =>
            {
                table.HasCheckConstraint("ck_app_settings_single_row", "id = 1");
                table.HasCheckConstraint(
                    "ck_app_settings_festival_range",
                    "festival_ends_at > festival_starts_at");
                table.HasCheckConstraint(
                    "ck_app_settings_voting_range",
                    "(voting_starts_at IS NULL AND voting_ends_at IS NULL) OR " +
                    "(voting_starts_at IS NOT NULL AND voting_ends_at IS NOT NULL AND voting_ends_at > voting_starts_at)");
                table.HasCheckConstraint(
                    "ck_app_settings_quest_max_award",
                    "quest_max_award >= 1 AND quest_max_award <= 10000");
                table.HasCheckConstraint(
                    "ck_app_settings_quest_cancel_window",
                    "quest_cancel_window_minutes >= 0 AND quest_cancel_window_minutes <= 1440");
                table.HasCheckConstraint(
                    "ck_app_settings_schedule_changeover",
                    "schedule_changeover_seconds >= 0");
                table.HasCheckConstraint(
                    "ck_app_settings_announcement_cooldown",
                    "announcement_cooldown_seconds >= 0");
            });

            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id)
                .HasColumnName("id")
                .ValueGeneratedNever()
                .HasDefaultValue(AppSettingsEntity.SingletonId);

            entity.Property(x => x.FestivalStartsAt).HasColumnName("festival_starts_at").IsRequired();
            entity.Property(x => x.FestivalEndsAt).HasColumnName("festival_ends_at").IsRequired();
            entity.Property(x => x.VotingStartsAt).HasColumnName("voting_starts_at");
            entity.Property(x => x.VotingEndsAt).HasColumnName("voting_ends_at");
            entity.Property(x => x.QuestEnabled).HasColumnName("quest_enabled").IsRequired();
            entity.Property(x => x.QuestMaxAward).HasColumnName("quest_max_award").IsRequired();
            entity.Property(x => x.QuestCancelWindowMinutes).HasColumnName("quest_cancel_window_minutes").IsRequired();
            entity.Property(x => x.ScheduleChangeoverSeconds).HasColumnName("schedule_changeover_seconds").IsRequired();
            entity.Property(x => x.AnnouncementCooldownSeconds).HasColumnName("announcement_cooldown_seconds").IsRequired();
            entity.Property(x => x.TcloudEventRolesJson)
                .HasColumnName("tcloud_event_roles")
                .HasColumnType("jsonb")
                .HasDefaultValueSql("'{}'::jsonb")
                .IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

            entity.HasData(new AppSettingsEntity
            {
                Id = AppSettingsEntity.SingletonId,
                FestivalStartsAt = AppSettingsEntity.DefaultFestivalStartsAt.ToUniversalTime(),
                FestivalEndsAt = AppSettingsEntity.DefaultFestivalEndsAt.ToUniversalTime(),
                QuestEnabled = false,
                QuestMaxAward = 100,
                QuestCancelWindowMinutes = 15,
                ScheduleChangeoverSeconds = 30,
                AnnouncementCooldownSeconds = 10,
                TcloudEventRolesJson = "{}",
                UpdatedAt = AppSettingsEntity.SeedUpdatedAt,
            });
        });
    }
}

public sealed class FanFanDbContextDesignTimeFactory : IDesignTimeDbContextFactory<FanFanDbContext>
{
    public FanFanDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<FanFanDbContext>();
        optionsBuilder.UseNpgsql("Host=127.0.0.1;Port=5432;Database=fanfan;Username=fanfan;Password=design-time");
        return new FanFanDbContext(optionsBuilder.Options);
    }
}
