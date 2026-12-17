using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Auth;

public sealed record EmailPasswordLoginForm(string Email, string Password);
public sealed record UserSettingsDto(bool ReceiveAllAnnouncements, bool ReceiveTelegramNotifications, bool ReceiveVkNotifications);
public sealed record UserSocialIdentityDto(string Provider);
public sealed record CurrentUserDto(Guid Id, string Username, string Role, int Number, string? Email,
    string AvatarSeed, bool HasPassword, object? Ticket, string[] Permissions, UserSettingsDto Settings,
    IEnumerable<UserSocialIdentityDto> SocialIdentities);

public sealed class UpdateCurrentUserInput : IInputModel
{
    [Required]
    public PatchField<string> Username { get; init; }
    [Required, RegularExpression("[A-Za-z0-9_-]{4,32}")]
    public PatchField<string> AvatarSeed { get; init; }
}

public sealed class UpdateUserSettingsInput : IInputModel
{
    public PatchField<bool> ReceiveAllAnnouncements { get; init; }
    public PatchField<bool> ReceiveTelegramNotifications { get; init; }
    public PatchField<bool> ReceiveVkNotifications { get; init; }
}

public static class AccountEndpoints
{
    public static void MapAccounts(this WebApplication app)
    {
        app.MapPost("/auth/login", (HttpContext context, Passwords passwords) => passwords.LoginAsync(context))
            .Accepts<EmailPasswordLoginForm>("application/x-www-form-urlencoded")
            .WithName("login").Produces(204);
        app.MapPost("/auth/logout", (HttpContext context, Sessions sessions) => sessions.LogoutAsync(context))
            .WithName("logout").Produces(204);

        var me = app.MapGroup("/me").RequireAuthorization();
        me.MapGet("", (CurrentUserProvider currentUser) => Profile(currentUser.RequireUser())).WithName("get_current_user");
        me.MapGet("/username-suggestion", async (FanFanDbContext db) =>
            new { Username = await Names.SuggestAsync(db) }).WithName("suggest_username");
        me.MapPatch("", UpdateAsync).WithName("update_current_user")
            .Accepts<UpdateCurrentUserInput>("application/json").Produces(204);
        me.MapPatch("/settings", PreferencesAsync).WithName("update_current_user_settings")
            .Accepts<UpdateUserSettingsInput>("application/json").Produces(204);
        me.MapPost("/password", (HttpContext context, Passwords passwords) => passwords.ChangeAsync(context))
            .WithName("change_current_user_password").Accepts<ChangePasswordInput>("application/json")
            .RequireRateLimiting("login").Produces(204);
        me.MapDelete("/connections/{provider}", UnlinkAsync).WithName("unlink_social_account").Produces(204);
        foreach (var provider in new[] { "telegram", "vk" })
        {
            me.MapPost($"/connections/{provider}/notifications", (CurrentUserProvider currentUser) =>
                NotificationGuard(currentUser.RequireUser(), provider)).WithName($"enable_{provider}_notifications").Produces(204);
        }
    }

    private static IResult NotificationGuard(Account account, string provider)
    {
        if (!account.Identities.Any(x => x.Provider == provider))
        {
            throw new NotFoundException("SOCIAL_ACCOUNT_NOT_LINKED");
        }

        throw new ConflictException(provider == "vk" ? "VK_MESSAGES_NOT_ALLOWED" : "TELEGRAM_BOT_BLOCKED");
    }

    private static CurrentUserDto Profile(Account user) => new(
        user.Id, user.Username, user.Role, user.Number, user.Email, user.AvatarSeed,
        user.PasswordHash != null, null, user.Permissions,
        new UserSettingsDto(user.ReceiveAllAnnouncements, user.ReceiveTelegramNotifications, user.ReceiveVkNotifications),
        user.Identities.Select(x => new UserSocialIdentityDto(x.Provider)));

    private static async Task<IResult> UpdateAsync(HttpContext context, CurrentUserProvider currentUser, FanFanDbContext db)
    {
        var input = await InputModelBinder.BindAndValidateAsync<UpdateCurrentUserInput>(context, context.RequestAborted);
        var user = currentUser.RequireUser();
        if (input.Username.HasValue)
        {
            Names.Check(input.Username.Value);
            user.Username = input.Username.Value;
        }
        if (input.AvatarSeed.HasValue)
        {
            user.AvatarSeed = input.AvatarSeed.Value;
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("USERNAME_ALREADY_TAKEN");
        }
        return Results.NoContent();
    }

    private static async Task<IResult> PreferencesAsync(HttpContext context, CurrentUserProvider currentUser, FanFanDbContext db)
    {
        var input = await InputModelBinder.BindAndValidateAsync<UpdateUserSettingsInput>(context, context.RequestAborted);
        var user = currentUser.RequireUser();
        if (input.ReceiveTelegramNotifications.BoxedValue is true || input.ReceiveVkNotifications.BoxedValue is true)
        {
            throw new InputValidationException([]);
        }

        if (input.ReceiveTelegramNotifications.HasValue)
        {
            user.ReceiveTelegramNotifications = false;
        }

        if (input.ReceiveVkNotifications.HasValue)
        {
            user.ReceiveVkNotifications = false;
        }

        if (input.ReceiveAllAnnouncements.HasValue)
        {
            user.ReceiveAllAnnouncements = input.ReceiveAllAnnouncements.Value;
        }

        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> UnlinkAsync(string provider, CurrentUserProvider currentUser, FanFanDbContext db)
    {
        var user = currentUser.RequireUser();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Account\" WHERE \"Id\" = {user.Id} FOR UPDATE");
        var links = await db.Set<SocialIdentity>().Where(x => x.AccountId == user.Id).ToListAsync();
        var link = links.SingleOrDefault(x => x.Provider == provider) ?? throw new NotFoundException("SOCIAL_ACCOUNT_NOT_LINKED");
        if (user.Email == null && links.Count == 1)
        {
            throw new ConflictException("CANNOT_REMOVE_LAST_SIGN_IN_METHOD");
        }

        db.Remove(link);
        if (provider == "vk")
        {
            user.ReceiveVkNotifications = false;
        }
        else
        {
            user.ReceiveTelegramNotifications = false;
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
