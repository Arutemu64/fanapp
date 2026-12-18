using FanFan.Api.Common;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

public sealed class FanFanDbContext(DbContextOptions<FanFanDbContext> options) : DbContext(options)
{
    public DbSet<AppSettingsEntity> AppSettings => Set<AppSettingsEntity>();

    public DbSet<UserEntity> Users => Set<UserEntity>();

    public DbSet<SocialIdentityEntity> SocialIdentities => Set<SocialIdentityEntity>();

    public DbSet<UserPermissionEntity> UserPermissions => Set<UserPermissionEntity>();

    public DbSet<AuthSessionEntity> AuthSessions => Set<AuthSessionEntity>();

    public DbSet<AuthCodeEntity> AuthCodes => Set<AuthCodeEntity>();

    public DbSet<RateLimitEntity> RateLimits => Set<RateLimitEntity>();

    public DbSet<CooldownEntity> Cooldowns => Set<CooldownEntity>();

    public DbSet<DataProtectionKeyEntity> DataProtectionKeys => Set<DataProtectionKeyEntity>();

    public DbSet<ScheduleEntryEntity> ScheduleEntries => Set<ScheduleEntryEntity>();

    public DbSet<ScheduleChangeEntity> ScheduleChanges => Set<ScheduleChangeEntity>();

    public DbSet<ScheduleSubscriptionEntity> ScheduleSubscriptions =>
        Set<ScheduleSubscriptionEntity>();

    public DbSet<TicketBatchEntity> TicketBatches => Set<TicketBatchEntity>();

    public DbSet<TicketEntity> Tickets => Set<TicketEntity>();

    public DbSet<SyncRunEntity> SyncRuns => Set<SyncRunEntity>();

    public DbSet<NominationEntity> Nominations => Set<NominationEntity>();

    public DbSet<ParticipantEntity> Participants => Set<ParticipantEntity>();

    public DbSet<VoteEntity> Votes => Set<VoteEntity>();

    public DbSet<QuestAwardEntity> QuestAwards => Set<QuestAwardEntity>();

    public DbSet<MailingEntity> Mailings => Set<MailingEntity>();

    public DbSet<NotificationEntity> Notifications => Set<NotificationEntity>();

    public DbSet<PushSubscriptionEntity> PushSubscriptions => Set<PushSubscriptionEntity>();

    public DbSet<NotificationDeliveryEntity> NotificationDeliveries =>
        Set<NotificationDeliveryEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureAppSettings(modelBuilder);
        ConfigureUsers(modelBuilder);
        ConfigureSocialIdentities(modelBuilder);
        ConfigureUserPermissions(modelBuilder);
        ConfigureExpiringState(modelBuilder);
        ConfigureDataProtectionKeys(modelBuilder);
        ConfigureSchedule(modelBuilder);
        ConfigureTicketsAndSync(modelBuilder);
        ConfigureVotingAndQuest(modelBuilder);
        ConfigureNotifications(modelBuilder);
    }

    private static void ConfigureNotifications(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MailingEntity>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Mailings_TotalCount_NonNegative",
                    "\"TotalCount\" >= 0"
                );
            });

            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.RolesJson).HasColumnType("jsonb");
            entity.Property(x => x.TotalCount).HasDefaultValue(0);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(x => x.ByUserId);
            entity.HasIndex(x => new { x.CreatedAt, x.Id }).IsDescending(true, true);

            entity
                .HasOne(x => x.ByUser)
                .WithMany()
                .HasForeignKey(x => x.ByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<NotificationEntity>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(x => new { x.UserId, x.CreatedAt }).IsDescending(false, true);

            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne<MailingEntity>()
                .WithMany()
                .HasForeignKey(x => x.MailingId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PushSubscriptionEntity>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NotificationDeliveryEntity>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_NotificationDeliveries_Attempts_NonNegative",
                    "\"Attempts\" >= 0"
                );
                table.HasCheckConstraint(
                    "CK_NotificationDeliveries_ValidLease",
                    "(\"Status\" = 'Sending') = (\"Lease\" IS NOT NULL)"
                );
            });

            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Channel).HasConversion<string>().HasMaxLength(32);
            entity
                .Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(32)
                .HasDefaultValue(DeliveryStatus.Pending);
            entity.Property(x => x.Attempts).HasDefaultValue(0);
            entity.Property(x => x.DueAt).HasDefaultValueSql("now()");
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(x => x.DueAt).HasFilter("\"DueAt\" IS NOT NULL");

            entity
                .HasOne<NotificationEntity>()
                .WithMany()
                .HasForeignKey(x => x.NotificationId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureVotingAndQuest(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NominationEntity>(entity =>
        {
            // Code and Title uniqueness are deferred in the migration so Cosplay2 replacements can swap names.
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.IsVotable).HasDefaultValue(false);
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<ParticipantEntity>(entity =>
        {
            // (NominationId, VotingNumber) uniqueness is deferred in the migration to allow swaps on sync.
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
            entity
                .HasOne(x => x.Nomination)
                .WithMany(n => n.Participants)
                .HasForeignKey(x => x.NominationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VoteEntity>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne<NominationEntity>()
                .WithMany()
                .HasForeignKey(x => x.NominationId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne<ParticipantEntity>()
                .WithMany()
                .HasForeignKey(x => new { x.ParticipantId, x.NominationId })
                .HasPrincipalKey(p => new { p.Id, p.NominationId })
                .HasConstraintName("FK_Votes_Participant_Nomination")
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QuestAwardEntity>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_QuestAwards_Amount_Positive", "\"Amount\" > 0");
            });

            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity
                .HasIndex(x => x.UserId)
                .HasDatabaseName("IX_QuestAwards_UserId_Active")
                .HasFilter("\"CancelledAt\" IS NULL");

            entity
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne(x => x.Awarder)
                .WithMany()
                .HasForeignKey(x => x.AwardedBy)
                .OnDelete(DeleteBehavior.SetNull);
            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.CancelledBy)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

    private static void ConfigureTicketsAndSync(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TicketBatchEntity>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_TicketBatches_Role",
                    "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')"
                );
                table.HasCheckConstraint("CK_TicketBatches_Amount_Positive", "\"Amount\" > 0");
            });

            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Role).HasMaxLength(32);
            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.IssuedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<TicketEntity>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Tickets_Role",
                    "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')"
                );
            });

            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Role).HasMaxLength(32).HasDefaultValue("visitor");
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.IssuedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity
                .HasOne(x => x.UsedByUser)
                .WithOne(u => u.Ticket)
                .HasForeignKey<TicketEntity>(x => x.UsedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity
                .HasOne(x => x.Batch)
                .WithMany(b => b.Tickets)
                .HasForeignKey(x => x.BatchId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SyncRunEntity>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_SyncRuns_ValidTimeRange",
                    "\"FinishedAt\" IS NULL OR \"StartedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\""
                );
            });

            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Source).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(x => x.Source).IsUnique().HasFilter("\"FinishedAt\" IS NULL");

            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.ByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

    private static void ConfigureSchedule(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ScheduleEntryEntity>(entity =>
        {
            entity.Property(x => x.Type).HasConversion<string>();
            // The migration defers SortOrder uniqueness until commit to allow swaps.
            entity.HasIndex(x => x.Number).IsUnique();
            entity.HasIndex(x => x.IsCurrent).IsUnique().HasFilter("\"IsCurrent\"");
            entity.ToTable(table =>
                table.HasCheckConstraint(
                    "CK_ScheduleEntries_State",
                    """
                    ("Type" = 'Event' AND "DurationSeconds" > 0 AND NOT ("IsSkipped" AND "IsCurrent"))
                    OR ("Type" = 'BlockStart' AND "DurationSeconds" = 0 AND "Number" IS NULL
                        AND "NominationTitle" IS NULL AND NOT "IsCurrent" AND NOT "IsSkipped")
                    """
                )
            );
        });

        modelBuilder.Entity<ScheduleChangeEntity>(entity =>
        {
            entity.Property(x => x.Type).HasConversion<string>();
            entity
                .HasOne(x => x.ChangedEvent)
                .WithMany()
                .HasForeignKey(x => x.ChangedEventId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne(x => x.RelatedEntry)
                .WithMany()
                .HasForeignKey(x => x.RelatedEntryId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ScheduleSubscriptionEntity>(entity =>
        {
            entity.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId);
            entity
                .HasOne<ScheduleChangeEntity>()
                .WithMany()
                .HasForeignKey(x => x.RemindedByChangeId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.ToTable(table =>
                table.HasCheckConstraint(
                    "CK_ScheduleSubscriptions_LeadMinutes",
                    "\"LeadMinutes\" BETWEEN 1 AND 240"
                )
            );
        });
    }

    private static void ConfigureAppSettings(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppSettingsEntity>(entity =>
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
        });
    }

    private static void ConfigureUsers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserEntity>(entity =>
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
        });
    }

    private static void ConfigureSocialIdentities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SocialIdentityEntity>(entity =>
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
        });
    }

    private static void ConfigureUserPermissions(ModelBuilder modelBuilder)
    {
        var quotedPermissions = string.Join(", ", Permissions.AllWireValues.Select(p => $"'{p}'"));

        modelBuilder.Entity<UserPermissionEntity>(entity =>
        {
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
        });
    }

    private static void ConfigureExpiringState(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuthSessionEntity>(entity =>
        {
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuthCodeEntity>(entity =>
        {
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<RateLimitEntity>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_RateLimits_Hits_NonNegative", "\"Hits\" >= 0");
            });
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<CooldownEntity>(entity =>
        {
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });
    }

    private static void ConfigureDataProtectionKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DataProtectionKeyEntity>(entity =>
        {
            entity.Property(x => x.Id).UseIdentityByDefaultColumn();
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });
    }
}
