using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Common.Identity;

/// <summary>Exposes the account authenticated for this request without another database query.</summary>
public sealed class CurrentUserProvider
{
    public UserEntity? User { get; internal set; }

    public Guid? Id => User?.Id;

    public Guid RequireId() => RequireUser().Id;

    public UserEntity RequireUser() =>
        User ?? throw new AuthenticationAppException(ErrorCodes.UserNotAuthenticated);
}
