using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Common.Identity;

/// <summary>Exposes the account authenticated for this request without another database query.</summary>
public sealed class CurrentUserProvider(TimeProvider clock)
{
    private static readonly TimeSpan RecentLogin = TimeSpan.FromMinutes(15);
    internal AuthSessionEntity? Session { get; set; }
    public UserEntity? User => Session?.User;
    public bool CanRecoverPassword => Session?.EmailVerifiedAt > clock.GetUtcNow() - RecentLogin;
    public bool RecentlyAuthenticated => Session?.CreatedAt > clock.GetUtcNow() - RecentLogin;

    internal string RequireRecentSession()
    {
        if (!RecentlyAuthenticated)
        {
            throw new AccessDeniedException(ErrorCodes.ReauthenticationRequired);
        }

        return Session!.TokenHash;
    }

    public Guid? Id => User?.Id;

    public Guid RequireId() => RequireUser().Id;

    public UserEntity RequireUser() =>
        User ?? throw new AuthenticationAppException(ErrorCodes.UserNotAuthenticated);
}
