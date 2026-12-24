using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Push;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Notifications;

public sealed class PushSubscriptionService(FanFanDbContext db, CurrentUserProvider currentUser)
{
    public async Task CreatePushSubscriptionAsync(
        CreatePushSubscriptionRequest input,
        CancellationToken ct
    )
    {
        if (!WebPushClient.IsSafeEndpointSyntax(input.Endpoint, out _))
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["body", "endpoint"],
                    "invalid",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        var userId = currentUser.RequireId();
        db.PushSubscriptions.Add(
            new PushSubscriptionEntity
            {
                UserId = userId,
                Endpoint = input.Endpoint,
                P256dh = input.P256dh,
                Auth = input.Auth,
            }
        );

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            throw new ConflictException(ErrorCodes.PushSubscriptionAlreadyExists);
        }
    }

    public async Task<CheckPushSubscriptionResponse> CheckPushSubscriptionAsync(
        CheckPushSubscriptionRequest input,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        var subscribed = await db
            .PushSubscriptions.AsNoTracking()
            .AnyAsync(s => s.UserId == userId && s.Endpoint == input.Endpoint, ct);
        return new CheckPushSubscriptionResponse(subscribed);
    }

    public async Task DeletePushSubscriptionAsync(
        DeletePushSubscriptionRequest input,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var subscription = await db
            .PushSubscriptions.FromSql(
                $"SELECT * FROM \"PushSubscriptions\" WHERE \"Endpoint\" = {input.Endpoint} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.PushSubscriptionNotFound);

        if (subscription.UserId != userId)
        {
            throw new AccessDeniedException();
        }

        db.PushSubscriptions.Remove(subscription);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
