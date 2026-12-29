using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Schedule;

public sealed class ScheduleChanges(FanFanDbContext db)
{
    public async Task<ListScheduleChangesResponse> ListAsync(
        int limit,
        string? cursor,
        CancellationToken ct
    )
    {
        if (limit is < 1 or > 100 || cursor?.Length > 200)
        {
            var field = cursor?.Length > 200 ? "cursor" : "limit";
            throw new InputValidationException(field);
        }

        var query = db.ScheduleChanges.AsNoTracking();
        if (cursor != null)
        {
            var after = KeysetCursor.Decode(cursor);
            query = query.Where(c =>
                EF.Functions.LessThan(
                    ValueTuple.Create(c.CreatedAt, c.Id),
                    ValueTuple.Create(after.T, after.Id)
                )
            );
        }

        var changes = await query
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .Take(limit + 1)
            .Select(c => new ScheduleChangeFullResponse(
                c.Id,
                c.Type,
                c.Origin,
                c.MailingId,
                c.NextEventChanged,
                c.ChangedEvent == null
                    ? null
                    : new ScheduleChangeEntryResponse(
                        c.ChangedEvent.Id,
                        c.ChangedEvent.Type,
                        c.ChangedEvent.Number,
                        c.ChangedEvent.Title
                    ),
                c.RelatedEntry == null
                    ? null
                    : new ScheduleChangeEntryResponse(
                        c.RelatedEntry.Id,
                        c.RelatedEntry.Type,
                        c.RelatedEntry.Number,
                        c.RelatedEntry.Title
                    ),
                c.User == null ? null : new UserRefResponse(c.User.Id, c.User.Username),
                c.CreatedAt
            ))
            .ToListAsync(ct);
        string? next = null;
        if (changes.Count > limit)
        {
            changes.RemoveAt(limit);
            var last = changes[^1];
            next = KeysetCursor.Encode(last.CreatedAt, last.Id);
        }

        return new ListScheduleChangesResponse(changes, next);
    }
}
