using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Schedule;

public sealed class Subscriptions(FanFanDbContext db, CurrentUserProvider currentUser)
{
    public async Task<ListSubscriptionsResponse> ListAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var subscriptions = await db
            .ScheduleSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.Event.SortOrder)
            .Select(s => new SubscriptionFullResponse(
                s.Id,
                s.LeadMinutes,
                new SubscriptionEventResponse(
                    s.EventId,
                    s.Event.Number,
                    s.Event.Title,
                    s.Event.IsSkipped
                        ? null
                        : db.ScheduleEntries.Count(e =>
                            e.Type == ScheduleEntryType.Event
                            && !e.IsSkipped
                            && e.SortOrder <= s.Event.SortOrder
                        )
                )
            ))
            .ToListAsync(ct);
        return new ListSubscriptionsResponse(subscriptions);
    }

    public async Task<CreateSubscriptionResponse> CreateAsync(
        CreateSubscriptionRequest input,
        CancellationToken ct
    )
    {
        var subscription = new ScheduleSubscriptionEntity
        {
            UserId = currentUser.RequireId(),
            EventId = input.EventId,
            LeadMinutes = input.LeadMinutes,
        };
        if (
            !await db.ScheduleEntries.AnyAsync(
                e => e.Id == input.EventId && e.Type == ScheduleEntryType.Event,
                ct
            )
        )
        {
            throw new NotFoundException(ErrorCodes.EventNotFound);
        }

        db.ScheduleSubscriptions.Add(subscription);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            throw new ConflictException(ErrorCodes.SubscriptionAlreadyExists);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }
            )
        {
            // An import removed the event between validation and insertion.
            throw new NotFoundException(ErrorCodes.EventNotFound);
        }

        return new CreateSubscriptionResponse(subscription.Id);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var deleted = await db
            .ScheduleSubscriptions.Where(s => s.Id == id && s.UserId == userId)
            .ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            if (await db.ScheduleSubscriptions.AnyAsync(s => s.Id == id, ct))
            {
                throw new AccessDeniedException();
            }

            throw new NotFoundException(ErrorCodes.SubscriptionNotFound);
        }
    }
}
