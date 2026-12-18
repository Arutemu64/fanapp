using FanFan.Api.Data;

namespace FanFan.Api.Features.Sync;

/// <summary>Execution state of one vendor sync run.</summary>
public sealed record SyncRunDto(
    Guid Id,
    SyncSource Source,
    SyncRunStatus Status,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Result,
    string? Error);

/// <summary>Availability and latest run for one sync source.</summary>
public sealed record SyncSourceStatusDto(
    SyncSource Source,
    bool Available,
    SyncRunDto? LastRun);

/// <summary>Status of all supported vendor sync sources.</summary>
public sealed record ListSyncSourcesOutput(IReadOnlyList<SyncSourceStatusDto> Sources);
