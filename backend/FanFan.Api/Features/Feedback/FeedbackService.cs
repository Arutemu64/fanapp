using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Feedback;

public sealed partial class FeedbackService(
    FanFanDbContext db,
    CurrentUserProvider currentUser,
    TimeProvider clock,
    ILogger<FeedbackService> logger
)
{
    [LoggerMessage(1, LogLevel.Information, "Feedback {FeedbackId} submitted by actor {ActorId}")]
    private static partial void LogFeedbackSubmitted(ILogger logger, Guid feedbackId, Guid actorId);

    public async Task<SubmitFeedbackResponse> SubmitAsync(
        SubmitFeedbackRequest input,
        CancellationToken ct
    )
    {
        var actorId = currentUser.RequireId();
        var feedback = new FeedbackEntity
        {
            Id = input.FeedbackId,
            UserId = actorId,
            Text = input.Text,
            CreatedAt = clock.GetUtcNow(),
        };

        db.Feedback.Add(feedback);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            db.ChangeTracker.Clear();
            var isReplay = await db
                .Feedback.AsNoTracking()
                .AnyAsync(
                    f => f.Id == input.FeedbackId && f.UserId == actorId && f.Text == input.Text,
                    ct
                );
            if (!isReplay)
            {
                throw new ConflictException(ErrorCodes.FeedbackAlreadyExists);
            }
        }

        LogFeedbackSubmitted(logger, input.FeedbackId, actorId);
        return new SubmitFeedbackResponse(input.FeedbackId);
    }

    public async Task<ListFeedbackResponse> ListAsync(
        int limit,
        string? cursor,
        CancellationToken ct
    )
    {
        KeysetCursor.ValidatePageQuery(limit, cursor);

        var query = db.Feedback.AsNoTracking();
        if (cursor is not null)
        {
            var after = KeysetCursor.Decode(cursor);
            query = query.Where(f =>
                EF.Functions.LessThan(
                    ValueTuple.Create(f.CreatedAt, f.Id),
                    ValueTuple.Create(after.T, after.Id)
                )
            );
        }

        var rows = await query
            .OrderByDescending(f => f.CreatedAt)
            .ThenByDescending(f => f.Id)
            .Take(limit + 1)
            .Select(f => new FeedbackResponse(
                f.Id,
                f.Text,
                f.CreatedAt,
                new UserRefResponse(f.User.Id, f.User.Username)
            ))
            .ToListAsync(ct);

        string? nextCursor = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(limit);
            var last = rows[^1];
            nextCursor = KeysetCursor.Encode(last.CreatedAt, last.Id);
        }

        return new ListFeedbackResponse(rows, nextCursor);
    }
}
