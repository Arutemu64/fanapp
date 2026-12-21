using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Schedule;

public sealed class ScheduleChanges(FanFanDbContext db)
{
    private sealed record Cursor(DateTimeOffset T, Guid Id);

    public async Task<ListScheduleChangesResponse> ListAsync(
        int limit,
        string? cursor,
        CancellationToken ct
    )
    {
        if (limit is < 1 or > 100 || cursor?.Length > 200)
        {
            var field = cursor?.Length > 200 ? "cursor" : "limit";
            throw new InputValidationException([
                new(
                    ["query", field],
                    "invalid",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        var query = db.ScheduleChanges.AsNoTracking();
        if (cursor != null)
        {
            var after = DecodeCursor(cursor);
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
            next = WebEncoders.Base64UrlEncode(
                JsonSerializer.SerializeToUtf8Bytes(
                    new Cursor(last.CreatedAt, last.Id),
                    FanFanJson.DefaultOptions
                )
            );
        }

        return new ListScheduleChangesResponse(changes, next);
    }

    private static Cursor DecodeCursor(string token)
    {
        try
        {
            var data = WebEncoders.Base64UrlDecode(token);
            var cursor = JsonSerializer.Deserialize<Cursor>(data, FanFanJson.DefaultOptions);
            if (cursor is null || cursor.T == default || cursor.Id == Guid.Empty)
            {
                throw new ConstraintViolationException(ErrorCodes.InvalidPageCursor);
            }

            return cursor with
            {
                T = cursor.T.ToUniversalTime(),
            };
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidPageCursor);
        }
    }
}
