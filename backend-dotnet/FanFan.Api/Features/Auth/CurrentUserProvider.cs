using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Auth;

/// <summary>Exposes the account authenticated for this request without another database query.</summary>
public sealed class CurrentUserProvider(Sessions sessions)
{
    public Account? User => sessions.Current?.Account;
    public Guid? Id => User?.Id;

    public Guid RequireId() => RequireUser().Id;

    public Account RequireUser() =>
        User ?? throw new AuthenticationAppException(ErrorCodes.UserNotAuthenticated);
}
