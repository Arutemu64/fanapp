using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

public sealed class FanFanDbContext(DbContextOptions<FanFanDbContext> options)
    : DbContext(options),
        IDataProtectionKeyContext
{
    public DbSet<FestivalSettingsEntity> FestivalSettings => Set<FestivalSettingsEntity>();

    public DbSet<UserEntity> Users => Set<UserEntity>();

    public DbSet<SocialIdentityEntity> SocialIdentities => Set<SocialIdentityEntity>();

    public DbSet<UserPermissionEntity> UserPermissions => Set<UserPermissionEntity>();

    public DbSet<AuthSessionEntity> AuthSessions => Set<AuthSessionEntity>();

    public DbSet<AuthCodeEntity> AuthCodes => Set<AuthCodeEntity>();

    public DbSet<RateLimitEntity> RateLimits => Set<RateLimitEntity>();

    public DbSet<CooldownEntity> Cooldowns => Set<CooldownEntity>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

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

    public DbSet<FeedbackEntity> Feedback => Set<FeedbackEntity>();

    /// <summary>Maps to PostgreSQL's built-in lower() so queries match expression indexes.</summary>
    [DbFunction("lower", IsBuiltIn = true)]
    public static string Lower(string value) =>
        throw new InvalidOperationException("Lower is only supported inside EF Core queries.");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new FestivalSettingsConfiguration());
        modelBuilder.ApplyConfiguration(new UserConfiguration());
        modelBuilder.ApplyConfiguration(new SocialIdentityConfiguration());
        modelBuilder.ApplyConfiguration(new UserPermissionConfiguration());
        modelBuilder.ApplyConfiguration(new AuthSessionConfiguration());
        modelBuilder.ApplyConfiguration(new AuthCodeConfiguration());
        modelBuilder.ApplyConfiguration(new RateLimitConfiguration());
        modelBuilder.ApplyConfiguration(new CooldownConfiguration());
        modelBuilder.ApplyConfiguration(new ScheduleEntryConfiguration());
        modelBuilder.ApplyConfiguration(new ScheduleChangeConfiguration());
        modelBuilder.ApplyConfiguration(new ScheduleSubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new TicketBatchConfiguration());
        modelBuilder.ApplyConfiguration(new TicketConfiguration());
        modelBuilder.ApplyConfiguration(new SyncRunConfiguration());
        modelBuilder.ApplyConfiguration(new NominationConfiguration());
        modelBuilder.ApplyConfiguration(new ParticipantConfiguration());
        modelBuilder.ApplyConfiguration(new VoteConfiguration());
        modelBuilder.ApplyConfiguration(new QuestAwardConfiguration());
        modelBuilder.ApplyConfiguration(new MailingConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationConfiguration());
        modelBuilder.ApplyConfiguration(new PushSubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationDeliveryConfiguration());
        modelBuilder.ApplyConfiguration(new FeedbackConfiguration());
    }
}
