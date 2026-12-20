using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Settings;

public sealed class InvalidFestivalTimeRangeException()
    : ConstraintViolationException(ErrorCodes.InvalidFestivalTimeRange);

public sealed class AppSettingsNotFoundException()
    : NotFoundException(ErrorCodes.AppSettingsNotFound);

public sealed partial class SettingsService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    PublicDeploymentResponse deployment,
    TimeProvider timeProvider,
    ILogger<SettingsService> logger
)
{
    [LoggerMessage(1, LogLevel.Information, "Festival settings updated by actor {ActorId}")]
    private static partial void Updated(ILogger logger, string actorId);

    public async Task<PublicConfigResponse> GetPublicConfigAsync(
        CancellationToken cancellationToken = default
    )
    {
        var settings = await db
            .FestivalSettings.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == FestivalSettingsEntity.SingletonId,
                cancellationToken
            )
            ?? throw new AppSettingsNotFoundException();

        return ProjectPublicConfig(settings, deployment);
    }

    public static PublicConfigResponse ProjectPublicConfig(
        FestivalSettingsEntity settings,
        PublicDeploymentResponse deployment
    ) =>
        new(
            FestivalStartsAt: settings.FestivalStartsAt,
            FestivalEndsAt: settings.FestivalEndsAt,
            QuestEnabled: settings.QuestEnabled,
            QuestMaxAward: settings.QuestMaxAward,
            ScheduleChangeoverSeconds: settings.ScheduleChangeoverSeconds,
            Deployment: deployment
        );

    public async Task<AppSettingsResponse> GetSettingsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var settings = await db
            .FestivalSettings.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == FestivalSettingsEntity.SingletonId,
                cancellationToken
            )
            ?? throw new AppSettingsNotFoundException();

        return new AppSettingsResponse(
            FestivalStartsAt: settings.FestivalStartsAt,
            FestivalEndsAt: settings.FestivalEndsAt,
            QuestEnabled: settings.QuestEnabled,
            QuestMaxAward: settings.QuestMaxAward,
            QuestCancelWindowMinutes: settings.QuestCancelWindowMinutes
        );
    }

    public async Task UpdateSettingsAsync(
        UpdateAppSettingsRequest input,
        string? actorId,
        CancellationToken cancellationToken = default
    )
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var settings = await db
            .FestivalSettings.FromSql(
                $"SELECT * FROM app_settings WHERE id = {FestivalSettingsEntity.SingletonId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new AppSettingsNotFoundException();

        var previous = ProjectPublicConfig(settings, deployment);
        var updated = ApplyFestivalSchedule(settings, input);
        updated |= ApplyQuestSettings(settings, input);

        if (!updated)
        {
            return;
        }

        var publicChanged = previous != ProjectPublicConfig(settings, deployment);
        if (publicChanged)
        {
            await outbox.PublishAsync(new ConfigUpdated());
        }

        settings.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (publicChanged)
        {
            await outbox.FlushOutgoingMessagesAsync();
        }

        Updated(logger, actorId ?? "unknown");
    }

    public static void EnsureValidFestivalRange(DateTimeOffset start, DateTimeOffset end)
    {
        if (end <= start)
        {
            throw new InvalidFestivalTimeRangeException();
        }
    }

    private static bool ApplyFestivalSchedule(
        FestivalSettingsEntity settings,
        UpdateAppSettingsRequest input
    )
    {
        if (!input.FestivalStartsAt.HasValue && !input.FestivalEndsAt.HasValue)
        {
            return false;
        }

        var nextStart = input.FestivalStartsAt.HasValue
            ? input.FestivalStartsAt.Value.ToUniversalTime()
            : settings.FestivalStartsAt;
        var nextEnd = input.FestivalEndsAt.HasValue
            ? input.FestivalEndsAt.Value.ToUniversalTime()
            : settings.FestivalEndsAt;

        EnsureValidFestivalRange(nextStart, nextEnd);
        settings.FestivalStartsAt = nextStart;
        settings.FestivalEndsAt = nextEnd;
        return true;
    }

    private static bool ApplyQuestSettings(
        FestivalSettingsEntity settings,
        UpdateAppSettingsRequest input
    )
    {
        var touched = false;

        if (input.QuestEnabled.HasValue)
        {
            settings.QuestEnabled = input.QuestEnabled.Value;
            touched = true;
        }

        if (input.QuestMaxAward.HasValue)
        {
            settings.QuestMaxAward = input.QuestMaxAward.Value;
            touched = true;
        }

        if (input.QuestCancelWindowMinutes.HasValue)
        {
            settings.QuestCancelWindowMinutes = input.QuestCancelWindowMinutes.Value;
            touched = true;
        }

        return touched;
    }
}
