using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace FanFan.Api.Features.Realtime;

/// <summary>Event names emitted by the live Server-Sent Events stream.</summary>
public enum SseEventName
{
    ConnectionEstablished,
    Ping,
    ScheduleUpdated,
    NotificationCreated,
    NotificationsUpdated,
    SyncRunUpdated,
    ConfigUpdated,
}

public static class SseEventNames
{
    public static string ToWireValue(this SseEventName name) =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(name.ToString());
}

/// <summary>Single Server-Sent Event frame emitted on <c>GET /events</c>.</summary>
public sealed record SseStreamItem(
    string Data,
    SseEventName Event,
    string? Id = null,
    [property: Range(0, int.MaxValue)] int? Retry = null
);
