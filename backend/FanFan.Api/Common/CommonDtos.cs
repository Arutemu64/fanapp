namespace FanFan.Api.Common;

/// <summary>Compact reference to a user attached to a record.</summary>
public sealed record UserRefResponse(Guid Id, string Username);
