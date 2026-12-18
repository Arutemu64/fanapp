using FanFan.Api.Data;
using FanFan.Api.Features.Auth;

namespace FanFan.Tests;

internal static class TestUser
{
    internal static async Task SignInAsync(
        FanFanDbContext db,
        HttpClient client,
        UserEntity user,
        string token
    )
    {
        db.AuthSessions.Add(
            new AuthSessionEntity
            {
                UserId = user.Id,
                TokenHash = SessionService.HashToken(token),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
            }
        );
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Add("Cookie", $"session_id={token}");
    }
}
