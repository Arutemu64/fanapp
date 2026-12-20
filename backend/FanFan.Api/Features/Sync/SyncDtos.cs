using FanFan.Api.Data;

namespace FanFan.Api.Features.Sync;

/// <summary>Execution state of one vendor sync run.</summary>
public sealed record SyncRunResponse(
    Guid Id,
    SyncSource Source,
    SyncRunStatus Status,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Result,
    string? Error
);

/// <summary>Availability and latest run for one sync source.</summary>
public sealed record SyncSourceStatusResponse(
    SyncSource Source,
    bool Available,
    SyncRunResponse? LastRun
);

/// <summary>Status of all supported vendor sync sources.</summary>
public sealed record ListSyncSourcesResponse(IReadOnlyList<SyncSourceStatusResponse> Sources);
