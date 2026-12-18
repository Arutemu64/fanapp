using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Auth;

public static class ClientIpResolver
{
    public static string? GetClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString();
}

/// <summary>Form payload for email and password sign-in.</summary>
public sealed record EmailPasswordLoginForm : IInputModel
{
    [Required, StrictEmailAddress]
    public required string Email { get; init; }

    [Required, MaxLength(128)]
    public required string Password { get; init; }
}

/// <summary>Self-hosted ALTCHA challenge wrapper.</summary>
public sealed record CaptchaChallengeDto(JsonObject? Challenge);

/// <summary>Request payload for issuing an email sign-in code.</summary>
public sealed record RequestLoginCodeBody : IInputModel
{
    [Required, StrictEmailAddress]
    public required string Email { get; init; }

    [MaxLength(4096)]
    public string? CaptchaToken { get; init; }
}

/// <summary>Request payload for consuming a six-digit email sign-in code.</summary>
public sealed record LoginWithCodeInput : IInputModel
{
    [Required, StrictEmailAddress]
    public required string Email { get; init; }

    [Required, MinLength(6), MaxLength(6), RegularExpression(@"^\d{6}$")]
    public required string Code { get; init; }
}

/// <summary>Request payload for confirming a pending email change.</summary>
public sealed record ConfirmEmailCodeInput : IInputModel
{
    [Required, MinLength(6), MaxLength(6), RegularExpression(@"^\d{6}$")]
    public required string Code { get; init; }
}

/// <summary>Request payload for starting an email address change.</summary>
public sealed record ChangeEmailInput : IInputModel
{
    [Required, StrictEmailAddress]
    public required string NewEmail { get; init; }
}

/// <summary>Request payload for setting or changing the current user's password.</summary>
public sealed record ChangePasswordInput : IInputModel
{
    [MaxLength(128)]
    public required string? OldPassword { get; init; }

    [Required, MinLength(10), MaxLength(128)]
    public required string NewPassword { get; init; }
}

/// <summary>Enabled OAuth providers in configured display order.</summary>
public sealed record OAuthProvidersOutput(IReadOnlyList<SocialProvider> Providers);
