using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Auth;

/// <summary>Exposes the account authenticated for this request without another database query.</summary>
public sealed class CurrentUserProvider(SessionService sessions)
{
    public UserEntity? User => sessions.CurrentUser;

    public Guid? Id => User?.Id;

    public Guid RequireId() => RequireUser().Id;

    public UserEntity RequireUser() =>
        User ?? throw new AuthenticationAppException(ErrorCodes.UserNotAuthenticated);
}
