using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Auth;

public static class ClientIpResolver
{
    public static string? GetClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString();
}

/// <summary>JSON payload for email and password sign-in.</summary>
public sealed record LoginRequest
{
    [Required, StrictEmailAddress]
    public required string Email { get; init; }

    [Required, MaxLength(128)]
    public required string Password { get; init; }
}

/// <summary>Self-hosted ALTCHA challenge wrapper.</summary>
public sealed record CaptchaChallengeResponse(Dictionary<string, JsonElement>? Challenge);

/// <summary>Request payload for issuing an email sign-in code.</summary>
public sealed record LoginCodeRequest
{
    [Required, StrictEmailAddress]
    public required string Email { get; init; }

    [MaxLength(4096)]
    public string? CaptchaToken { get; init; }
}

/// <summary>Request payload for consuming a six-digit email sign-in code.</summary>
public sealed record LoginWithCodeRequest
{
    [Required, StrictEmailAddress]
    public required string Email { get; init; }

    [Required, MinLength(6), MaxLength(6), RegularExpression(@"^\d{6}$")]
    public required string Code { get; init; }
}

/// <summary>Request payload for confirming a pending email change.</summary>
public sealed record ConfirmEmailCodeRequest
{
    [Required, MinLength(6), MaxLength(6), RegularExpression(@"^\d{6}$")]
    public required string Code { get; init; }
}

/// <summary>Request payload for starting an email address change.</summary>
public sealed record ChangeEmailRequest
{
    [Required, StrictEmailAddress]
    public required string NewEmail { get; init; }
}

/// <summary>Request payload for setting or changing the current user's password.</summary>
public sealed record ChangePasswordRequest
{
    [MaxLength(128)]
    public string? OldPassword { get; init; }

    [Required, MinLength(PasswordPolicy.MinimumLength), MaxLength(128)]
    public required string NewPassword { get; init; }
}

/// <summary>Enabled OAuth providers in configured display order.</summary>
public sealed record OAuthProvidersResponse(IReadOnlyList<SocialProvider> Providers);

/// <summary>Provider authorization URL to initiate account linking.</summary>
public sealed record AccountLinkResponse(Uri AuthorizationUrl);
