using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Users;

public sealed class UserRegistrationService(
    FanFanDbContext db,
    IServiceScopeFactory scopes,
    TimeProvider clock
)
{
    public async Task<UserEntity> GetOrCreateVisitorByEmailAsync(
        string email,
        CancellationToken cancellationToken
    )
    {
        var existing = await db
            .Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var createDb = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            try
            {
                return await CreateVisitorAsync(createDb, email, cancellationToken);
            }
            catch (ConflictException ex) when (ex.Code == ErrorCodes.EmailAlreadyExists)
            {
                var raced = await createDb
                    .Users.AsNoTracking()
                    .SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
                if (raced is not null)
                {
                    return raced;
                }
            }
            catch (ConflictException ex) when (ex.Code == ErrorCodes.UsernameAlreadyTaken)
            {
                // Retry with another random username candidate.
            }
        }

        throw new InvalidOperationException("Could not provision user account for login code.");
    }

    // Social identity and visitor must commit in the caller's transaction.
    internal Task<UserEntity> CreateSocialVisitorAsync(CancellationToken ct) =>
        CreateVisitorAsync(db, null, ct);

    private async Task<UserEntity> CreateVisitorAsync(
        FanFanDbContext context,
        string? email,
        CancellationToken ct
    )
    {
        var user = new UserEntity
        {
            Username = await UsernameCatalog.SuggestAvailableAsync(context, ct),
            Email = email,
            Role = UserRoles.ToWireValue(UserRole.Visitor),
        };
        await UsernameCatalog.InsertWithUniqueNumberAsync(context, user, clock, ct);
        return user;
    }
}
