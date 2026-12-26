using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Schedule;

public sealed partial class ScheduleEditor(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    CurrentUserProvider user,
    ScheduleCache cache,
    TimeProvider clock
)
{
    private async Task<List<ScheduleEntryEntity>> LockProgrammeAsync(CancellationToken ct)
    {
        // The schedule may be empty. A row lock alone cannot serialize two first imports.
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('schedule:edit', 0))",
            ct
        );
        return await db.ScheduleEntries.OrderBy(e => e.SortOrder).ToListAsync(ct);
    }

    private async Task CommitAsync(
        IDbContextTransaction transaction,
        ScheduleUpdated update,
        CancellationToken ct
    )
    {
        await outbox.PublishAsync(update);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        cache.Invalidate();
        await outbox.FlushOutgoingMessagesAsync();
    }

    public async Task ImportAsync(IReadOnlyList<ScheduleRow> rows, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var previous = await LockProgrammeAsync(ct);
        var numbered = previous.Where(e => e.Number.HasValue).ToDictionary(e => e.Number!.Value);
        var blocks = previous
            .Where(e => e.Type == ScheduleEntryType.BlockStart)
            .GroupBy(e => e.Title, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => new Queue<ScheduleEntryEntity>(g),
                StringComparer.Ordinal
            );
        var orphaned = previous.ToHashSet();
        var order = 0;
        foreach (var row in rows)
        {
            ScheduleEntryEntity? entry = null;
            if (row.Number is int number)
            {
                entry = numbered.GetValueOrDefault(number);
            }
            else if (
                row.Type == ScheduleEntryType.BlockStart
                && blocks.TryGetValue(row.Title, out var matches)
            )
            {
                matches.TryDequeue(out entry);
            }

            // Breaks have no stable identity. Several can share the same title.
            if (entry is null)
            {
                entry = new ScheduleEntryEntity
                {
                    Type = row.Type,
                    Number = row.Number,
                    Title = row.Title,
                };
                db.ScheduleEntries.Add(entry);
            }
            else
            {
                orphaned.Remove(entry);
                entry.Title = row.Title;
            }

            entry.DurationSeconds = row.DurationSeconds;
            entry.NominationTitle = row.NominationTitle;
            entry.SortOrder = ++order;
        }

        db.ScheduleEntries.RemoveRange(orphaned);
        await CommitAsync(transaction, new ScheduleUpdated(), ct);
    }

    public Task SetCurrentAsync(Guid? id, CancellationToken ct) =>
        EditAsync(ScheduleChangeType.SetAsCurrent, id, null, ct);

    public Task UpdateEventAsync(Guid id, UpdateScheduleEventRequest input, CancellationToken ct)
    {
        if (input.PlaceAfterEntryId.HasValue)
        {
            return EditAsync(ScheduleChangeType.Moved, id, input.PlaceAfterEntryId.Value, ct);
        }

        var type = input.IsSkipped.Value
            ? ScheduleChangeType.Skipped
            : ScheduleChangeType.Unskipped;
        return EditAsync(type, id, null, ct);
    }

    private async Task EditAsync(
        ScheduleChangeType type,
        Guid? id,
        Guid? afterId,
        CancellationToken ct
    )
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entries = await LockProgrammeAsync(ct);
        await ApplyLockedEditAsync(
            transaction,
            entries,
            ScheduleChangeOrigin.User,
            user.RequireId(),
            type,
            id,
            afterId,
            ct
        );
    }

    private async Task<bool> ApplyLockedEditAsync(
        IDbContextTransaction transaction,
        List<ScheduleEntryEntity> entries,
        ScheduleChangeOrigin origin,
        Guid? actorId,
        ScheduleChangeType type,
        Guid? id,
        Guid? afterId,
        CancellationToken ct
    )
    {
        var current = entries.SingleOrDefault(e => e.IsCurrent);
        var target = entries.Find(e => e.Id == id && e.Type == ScheduleEntryType.Event);
        var previous = PreviousEntry(entries, target);
        // A replay of a successful request must not spend the cooldown or announce twice.
        if (IsReplay(type, id, afterId, current, target, previous))
        {
            return false;
        }

        await CheckCooldownAsync(ct);
        if (id.HasValue && target is null)
        {
            throw new NotFoundException(ErrorCodes.EventNotFound);
        }

        var next = NextEvent(entries);
        Guid? relatedId = null;
        switch (type)
        {
            case ScheduleChangeType.SetAsCurrent:
                relatedId = current?.Id;
                await SwitchCurrentAsync(current, target, ct);
                break;
            case ScheduleChangeType.Moved:
                relatedId = previous?.Id;
                Move(entries, target!, afterId);
                break;
            default:
                SetSkipped(target!, type == ScheduleChangeType.Skipped);
                break;
        }

        var change = new ScheduleChangeEntity
        {
            Type = type,
            ChangedEventId = id,
            RelatedEntryId = relatedId,
            Origin = origin,
            UserId = actorId,
            NextEventChanged =
                type == ScheduleChangeType.SetAsCurrent || next != NextEvent(entries),
            CreatedAt = clock.GetUtcNow(),
        };
        await RecordChangeAsync(transaction, change, ct);
        return true;
    }

    private static bool IsReplay(
        ScheduleChangeType type,
        Guid? id,
        Guid? afterId,
        ScheduleEntryEntity? current,
        ScheduleEntryEntity? target,
        ScheduleEntryEntity? previous
    ) =>
        type switch
        {
            ScheduleChangeType.SetAsCurrent => current?.Id == id,
            ScheduleChangeType.Moved => target != null && previous?.Id == afterId,
            ScheduleChangeType.Skipped => target?.IsSkipped == true,
            ScheduleChangeType.Unskipped => target?.IsSkipped == false,
            _ => false,
        };

    private async Task RecordChangeAsync(
        IDbContextTransaction transaction,
        ScheduleChangeEntity change,
        CancellationToken ct
    )
    {
        db.Mailings.Add(
            new MailingEntity
            {
                Id = change.MailingId,
                Status = MailingStatus.Pending,
                ByUserId = change.UserId,
                Body = null,
                RolesJson = null,
                TotalCount = 0,
                CreatedAt = change.CreatedAt,
                UpdatedAt = change.CreatedAt,
            }
        );
        db.ScheduleChanges.Add(change);
        await CommitAsync(
            transaction,
            new ScheduleUpdated(ChangeId: change.Id, OccurredAt: change.CreatedAt),
            ct
        );
    }

    private async Task CheckCooldownAsync(CancellationToken ct)
    {
        var last = await db.ScheduleChanges.MaxAsync(c => (DateTimeOffset?)c.CreatedAt, ct);
        if (last is null)
        {
            return;
        }

        var cooldown = await db
            .FestivalSettings.Select(s => s.AnnouncementCooldownSeconds)
            .SingleAsync(ct);
        var remaining = cooldown - (clock.GetUtcNow() - last.Value).TotalSeconds;
        if (remaining > 0)
        {
            throw new RateLimitedException(
                ErrorCodes.ScheduleEditTooFast,
                (int)Math.Ceiling(remaining)
            );
        }
    }

    public async Task UndoAsync(Guid changeId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entries = await LockProgrammeAsync(ct);
        var change = await db.ScheduleChanges.SingleOrDefaultAsync(c => c.Id == changeId, ct)
            ?? throw new NotFoundException(ErrorCodes.ScheduleChangeNotFound);

        if (change.Type == ScheduleChangeType.SetAsCurrent)
        {
            var current = entries.SingleOrDefault(e => e.IsCurrent);
            if (change.ChangedEventId != current?.Id)
            {
                throw new ConflictException(ErrorCodes.OutdatedScheduleChange);
            }

            await SwitchCurrentAsync(current, change.RelatedEntry, ct);
        }
        else if (change.Type == ScheduleChangeType.Moved)
        {
            Move(entries, change.ChangedEvent!, change.RelatedEntryId);
        }
        else
        {
            SetSkipped(change.ChangedEvent!, change.Type == ScheduleChangeType.Unskipped);
        }

        await BroadcastService.CancelAsync(db, change.MailingId, clock.GetUtcNow(), ct);
        db.ScheduleChanges.Remove(change);
        await CommitAsync(
            transaction,
            new ScheduleUpdated(RetractedMailingId: change.MailingId),
            ct
        );
    }

    private async Task SwitchCurrentAsync(
        ScheduleEntryEntity? current,
        ScheduleEntryEntity? target,
        CancellationToken ct
    )
    {
        if (target?.IsSkipped == true)
        {
            throw new ConstraintViolationException(ErrorCodes.SkippedEventNotAllowed);
        }

        if (current != null)
        {
            // Release the partial unique index before claiming it for another event.
            current.IsCurrent = false;
            await db.SaveChangesAsync(ct);
        }

        if (target != null)
        {
            target.IsCurrent = true;
        }
    }

    private static void SetSkipped(ScheduleEntryEntity target, bool skipped)
    {
        if (skipped && target.IsCurrent)
        {
            throw new ConstraintViolationException(ErrorCodes.CurrentEventNotAllowed);
        }

        target.IsSkipped = skipped;
    }

    private static Guid? NextEvent(List<ScheduleEntryEntity> entries)
    {
        var current = entries.FindIndex(e => e.IsCurrent);
        if (current < 0)
        {
            return null;
        }

        return entries
            .Skip(current + 1)
            .FirstOrDefault(e => e.Type == ScheduleEntryType.Event && !e.IsSkipped)
            ?.Id;
    }

    private static ScheduleEntryEntity? PreviousEntry(
        List<ScheduleEntryEntity> entries,
        ScheduleEntryEntity? target
    )
    {
        var index = target is null ? -1 : entries.IndexOf(target);
        return index > 0 ? entries[index - 1] : null;
    }

    private static void Move(
        List<ScheduleEntryEntity> entries,
        ScheduleEntryEntity target,
        Guid? afterId
    )
    {
        if (target.Id == afterId)
        {
            throw new ConstraintViolationException(ErrorCodes.SameEventsAreNotAllowed);
        }

        entries.Remove(target);
        var index = entries.FindIndex(e => e.Id == afterId);
        if (afterId.HasValue && index < 0)
        {
            throw new NotFoundException(ErrorCodes.EventNotFound);
        }

        entries.Insert(index + 1, target);
        for (var i = 0; i < entries.Count; i++)
        {
            entries[i].SortOrder = i + 1;
        }
    }
}
