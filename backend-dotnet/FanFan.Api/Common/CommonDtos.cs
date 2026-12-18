namespace FanFan.Api.Common;

/// <summary>Compact reference to a user attached to a record.</summary>
public sealed record UserRefDto(Guid Id, string Username);
