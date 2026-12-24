using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Feedback;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Quest;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Settings;
using FanFan.Api.Features.Sync;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Features.Users;
using FanFan.Api.Features.Voting;

namespace FanFan.Api.Bootstrap;

internal static class FeaturesRegistration
{
    public static void AddFanFanFeatures(this IServiceCollection services)
    {
        services.AddSingleton<Argon2idHasher>();
        services.AddSingleton<ExpiringStateStore>();
        services.AddSingleton<SyncRunTracker>();
        services.AddSingleton<DeliveryWorker>();

        services.AddScoped<SettingsService>();
        services.AddHybridCache();
        services.AddSingleton<ScheduleCache>();
        services.AddSingleton<PublicConfigCache>();
        services.AddScoped<ScheduleService>();
        services.AddScoped<ScheduleEditor>();
        services.AddScoped<ScheduleChanges>();
        services.AddScoped<Subscriptions>();
        services.AddScoped<SessionService>();
        services.AddScoped<CurrentUserProvider>();
        services.AddScoped<CaptchaService>();
        services.AddScoped<PasswordAuthService>();
        services.AddScoped<EmailCodeService>();
        services.AddScoped<SocialAuthService>();
        services.AddScoped<UserRegistrationService>();
        services.AddScoped<SocialAccountService>();
        services.AddScoped<CurrentUserService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<TicketService>();
        services.AddScoped<TicketImportService>();
        services.AddScoped<CosplayImportService>();
        services.AddScoped<VotingService>();
        services.AddScoped<QuestService>();
        services.AddScoped<NotificationFanOut>();
        services.AddScoped<ChannelSender>();
        services.AddScoped<TelegramSender>();
        services.AddScoped<VkSender>();
        services.AddScoped<PushSender>();
        services.AddScoped<NotificationService>();
        services.AddScoped<BroadcastService>();
        services.AddScoped<PushSubscriptionService>();
        services.AddScoped<ScheduleChangeNotifications>();
        services.AddScoped<FeedbackService>();
        services.AddScoped<SyncExecutor>();
        services.AddScoped<SyncService>();
    }
}
