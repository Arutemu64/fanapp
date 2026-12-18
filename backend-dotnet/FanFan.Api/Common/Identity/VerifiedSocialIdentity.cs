namespace FanFan.Api.Common.Identity;

public sealed record VerifiedSocialIdentity(
    SocialProvider Provider,
    string Subject,
    long ProviderUserId
);
