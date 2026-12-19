using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Schedule;

public sealed class ScheduleService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    TimeProvider clock
)
{
    public async Task<ScheduleDto> ReadAsync(CancellationToken ct)
    {
        var entries = await db
            .ScheduleEntries.AsNoTracking()
            .OrderBy(e => e.SortOrder)
            .ToListAsync(ct);
        var programme = new List<ScheduleEntryDto>();
        Guid? current = null;
        var position = 0;
        foreach (var entry in entries)
        {
            if (entry.Type == ScheduleEntryType.BlockStart)
            {
                programme.Add(new ScheduleBlockStartDto(entry.Id, entry.Title));
                continue;
            }

            if (entry.IsCurrent)
            {
                current = entry.Id;
            }

            programme.Add(
                new ScheduleEventFullDto(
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

        return new ScheduleDto(current, programme);
    }

    public Task<ScheduleSettingsDto> GetSettingsAsync(CancellationToken ct) =>
        db
            .FestivalSettings.AsNoTracking()
            .Select(s => new ScheduleSettingsDto(
                s.AnnouncementCooldownSeconds,
                s.ScheduleChangeoverSeconds
            ))
            .SingleAsync(ct);

    public async Task UpdateSettingsAsync(UpdateScheduleSettingsInput input, CancellationToken ct)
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

        if (
            input.ChangeoverSeconds.HasValue
            && settings.ScheduleChangeoverSeconds != input.ChangeoverSeconds.Value
        )
        {
            settings.ScheduleChangeoverSeconds = input.ChangeoverSeconds.Value;
            await outbox.PublishAsync(new ConfigUpdated());
        }

        if (!db.ChangeTracker.HasChanges())
        {
            return;
        }

        settings.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await outbox.FlushOutgoingMessagesAsync();
    }
}
