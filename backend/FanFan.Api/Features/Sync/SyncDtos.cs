using FanFan.Api.Data;

namespace FanFan.Api.Features.Sync;

public sealed record SyncRunResponse(
    Guid Id,
    SyncSource Source,
    SyncRunStatus Status,
    DateTimeOffset CreatedAt,
    SyncTrigger? Trigger,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Result,
    string? Error,
    int? NewTickets,
    int? RevokedTickets
)
{
    internal static SyncRunResponse From(SyncRunEntity run) =>
        new(
            run.Id,
            run.Source,
            run.Status,
            run.CreatedAt,
            run.Trigger,
            run.StartedAt,
            run.FinishedAt,
            run.Result,
            run.Error,
            run.NewTickets,
            run.RevokedTickets
        );
}

public sealed record SyncSourceStatusResponse(
    SyncSource Source,
    bool Available,
    SyncRunResponse? LastRun,
    DateTimeOffset? LastSuccessAt,
    IReadOnlyList<SyncRunResponse> RecentRuns
);

public sealed record ListSyncSourcesResponse(IReadOnlyList<SyncSourceStatusResponse> Sources);
