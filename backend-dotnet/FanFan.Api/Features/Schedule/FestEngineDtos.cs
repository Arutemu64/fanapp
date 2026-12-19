using System.Text.Json.Serialization;

namespace FanFan.Api.Features.Schedule;

public enum FestEngineWebhookStatus
{
    [JsonStringEnumMemberName("updated")]
    Updated,

    [JsonStringEnumMemberName("unchanged")]
    Unchanged,

    [JsonStringEnumMemberName("ignored")]
    Ignored,

    [JsonStringEnumMemberName("stale")]
    Stale,
}

public sealed record FestEngineWebhookResponse(FestEngineWebhookStatus Status);

public sealed record FestEngineRow(string? Num = null, string? RowType = null);

public sealed record FestEngineEventData(FestEngineRow? Row = null, string? AfterNum = null);

public sealed class FestEngineEvent
{
    public required string Type { get; init; }

    public required DateTimeOffset Timestamp { get; init; }

    public FestEngineEventData Data { get; init; } = new();

    public bool IsStale(DateTimeOffset now) =>
        FestEngineEvents.IsCueType(Type) && now - Timestamp > FestEngineEvents.CueMaxAge;
}
