using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FanFan.Api.Features.Schedule;

public sealed partial class ScheduleEditor
{
    [LoggerMessage(
        1,
        LogLevel.Warning,
        "Stage console unmove ignored for event {EventId} (movedByConsole={MovedByConsole}, stillInPlace={StillInPlace})"
    )]
    private static partial void LogUnmoveIgnored(
        ILogger logger,
        Guid eventId,
        bool movedByConsole,
        bool stillInPlace
    );

    public async Task<bool> ApplyStageConsoleActionAsync(
        StageConsoleActionInput input,
        ILogger logger,
        CancellationToken ct
    )
    {
        var canManage = await db.FestivalSettings.AnyAsync(
            s => s.Id == FestivalSettingsEntity.SingletonId && s.FestEngineEnabled,
            ct
        );
        if (!canManage)
        {
            throw new AccessDeniedException(ErrorCodes.AccessDenied);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entries = await LockProgrammeAsync(ct);
        var target = FindEventByNumber(entries, input.Number);

        switch (input.Action)
        {
            case StageConsoleAction.SetCurrent:
                return await ApplyLockedEditAsync(
                    transaction,
                    entries,
                    ScheduleChangeOrigin.FestEngine,
                    actorId: null,
                    ScheduleChangeType.SetAsCurrent,
                    target.Id,
                    null,
                    ct
                );
            case StageConsoleAction.Skip:
                return await ApplyLockedEditAsync(
                    transaction,
                    entries,
                    ScheduleChangeOrigin.FestEngine,
                    actorId: null,
                    ScheduleChangeType.Skipped,
                    target.Id,
                    null,
                    ct
                );
            case StageConsoleAction.Unskip:
                return await ApplyLockedEditAsync(
                    transaction,
                    entries,
                    ScheduleChangeOrigin.FestEngine,
                    actorId: null,
                    ScheduleChangeType.Unskipped,
                    target.Id,
                    null,
                    ct
                );
            case StageConsoleAction.Move:
                var afterEvent = FindEventByNumber(entries, input.AfterNumber);
                return await ApplyLockedEditAsync(
                    transaction,
                    entries,
                    ScheduleChangeOrigin.FestEngine,
                    actorId: null,
                    ScheduleChangeType.Moved,
                    target.Id,
                    afterEvent.Id,
                    ct
                );
            case StageConsoleAction.Unmove:
                return await ApplyStageConsoleUnmoveAsync(
                    transaction,
                    entries,
                    target,
                    input.AfterNumber,
                    logger,
                    ct
                );
            default:
                throw new ArgumentOutOfRangeException(nameof(input), input.Action, null);
        }
    }

    private async Task<bool> ApplyStageConsoleUnmoveAsync(
        IDbContextTransaction transaction,
        List<ScheduleEntryEntity> entries,
        ScheduleEntryEntity target,
        int? afterNumber,
        ILogger logger,
        CancellationToken ct
    )
    {
        var latestChange = await db
            .ScheduleChanges.AsNoTracking()
            .Where(c => c.ChangedEventId == target.Id)
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .FirstOrDefaultAsync(ct);

        var movedByConsole =
            latestChange is not null
            && latestChange.Type == ScheduleChangeType.Moved
            && latestChange.Origin == ScheduleChangeOrigin.FestEngine;

        var previous = PreviousEntry(entries, target);
        var stillInPlace =
            afterNumber.HasValue
            && previous is { Type: ScheduleEntryType.Event }
            && previous.Number == afterNumber.Value;

        if (latestChange is null || !movedByConsole || !stillInPlace)
        {
            LogUnmoveIgnored(logger, target.Id, movedByConsole, stillInPlace);
            return false;
        }

        return await ApplyLockedEditAsync(
            transaction,
            entries,
            ScheduleChangeOrigin.FestEngine,
            actorId: null,
            ScheduleChangeType.Moved,
            target.Id,
            latestChange.RelatedEntryId,
            ct
        );
    }

    private static ScheduleEntryEntity FindEventByNumber(
        List<ScheduleEntryEntity> entries,
        int? number
    )
    {
        if (number is null)
        {
            throw new NotFoundException(ErrorCodes.EventNotFound);
        }

        return entries.Find(e => e.Type == ScheduleEntryType.Event && e.Number == number.Value)
            ?? throw new NotFoundException(ErrorCodes.EventNotFound);
    }
}
