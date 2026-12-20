using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Users;

public sealed class UserRegistrationService(FanFanDbContext db, TimeProvider clock)
{
    // The verified identity, visitor and first session share the caller's transaction.
    internal async Task<UserEntity> CreateVisitorAsync(string? email, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await InsertVisitorAsync(email, ct);
            }
            catch (ConflictException ex)
                when (ex.Code == ErrorCodes.UsernameAlreadyTaken && attempt < 2)
            {
                // Pick a different name if another registration claimed it.
            }
        }
    }

    private async Task<UserEntity> InsertVisitorAsync(string? email, CancellationToken ct)
    {
        var user = new UserEntity
        {
            Username = await UsernameCatalog.SuggestAvailableAsync(db, ct),
            Email = email,
            Role = UserRoles.ToWireValue(UserRole.Visitor),
        };
        await UsernameCatalog.InsertWithUniqueNumberAsync(db, user, clock, ct);
        return user;
    }
}
