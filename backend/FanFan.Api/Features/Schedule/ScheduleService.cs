using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Settings;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Schedule;

public sealed class ScheduleService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    PublicConfigCache publicConfig,
    TimeProvider clock
)
{
    public async Task<ScheduleResponse> ReadAsync(CancellationToken ct)
    {
        var entries = await db
            .ScheduleEntries.AsNoTracking()
            .OrderBy(e => e.SortOrder)
            .ToListAsync(ct);
        var programme = new List<ScheduleEntryResponse>();
        Guid? current = null;
        var position = 0;
        foreach (var entry in entries)
        {
            if (entry.Type == ScheduleEntryType.BlockStart)
            {
                programme.Add(new ScheduleBlockStartResponse(entry.Id, entry.Title));
                continue;
            }

            if (entry.IsCurrent)
            {
                current = entry.Id;
            }

            programme.Add(
                new ScheduleEventFullResponse(
                    entry.Id,
                    entry.Title,
                    entry.Number,
                    entry.DurationSeconds,
                    entry.IsSkipped,
                    entry.NominationTitle,
                    entry.IsSkipped ? null : ++position
                )
            );
        }

        return new ScheduleResponse(current, programme);
    }

    public Task<ScheduleSettingsResponse> GetSettingsAsync(CancellationToken ct) =>
        db
            .FestivalSettings.AsNoTracking()
            .Select(s => new ScheduleSettingsResponse(
                s.AnnouncementCooldownSeconds,
                s.ScheduleChangeoverSeconds
            ))
            .SingleAsync(ct);

    public async Task UpdateSettingsAsync(UpdateScheduleSettingsRequest input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var settings = await db
            .FestivalSettings.FromSql(
                $"SELECT * FROM app_settings WHERE id = {FestivalSettingsEntity.SingletonId} FOR UPDATE"
            )
            .SingleAsync(ct);
        if (input.AnnouncementCooldownSeconds.HasValue)
        {
            settings.AnnouncementCooldownSeconds = input.AnnouncementCooldownSeconds.Value;
        }

        var changeover = input.ChangeoverSeconds.HasValue
            ? input.ChangeoverSeconds.Value
            : settings.ScheduleChangeoverSeconds;
        var publicChanged = settings.ScheduleChangeoverSeconds != changeover;
        if (publicChanged)
        {
            settings.ScheduleChangeoverSeconds = changeover;
            await outbox.PublishAsync(new ConfigUpdated());
        }

        if (!db.ChangeTracker.HasChanges())
        {
            return;
        }

        settings.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (publicChanged)
        {
            publicConfig.Invalidate();
            await outbox.FlushOutgoingMessagesAsync();
        }
    }
}
