using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.TicketsCloud;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Tickets;

public sealed record SyncTicketsResult(int NewTicketsCount, int RevokedTicketsCount);

public sealed partial class TicketImportService(
    FanFanDbContext db,
    ITicketsCloudClient ticketsCloud,
    TimeProvider clock,
    ILogger<TicketImportService> logger
)
{
    private const int CommitBatchSize = 200;

    [LoggerMessage(
        1,
        LogLevel.Warning,
        "Imported barcode already belongs to another ticket {TicketId}"
    )]
    private static partial void LogBarcodeCollision(ILogger logger, Guid ticketId);

    [LoggerMessage(2, LogLevel.Information, "Imported ticket {TicketId}")]
    private static partial void LogTicketAdded(ILogger logger, Guid ticketId);

    [LoggerMessage(3, LogLevel.Information, "Revoked ticket {TicketId}")]
    private static partial void LogTicketRevoked(ILogger logger, Guid ticketId);

    [LoggerMessage(
        4,
        LogLevel.Information,
        "TicketsCloud order {OrderId} processed ({NewTickets} new)"
    )]
    private static partial void LogOrderProcessed(ILogger logger, string orderId, int newTickets);

    [LoggerMessage(5, LogLevel.Information, "TicketsCloud sync progress ({NewTickets} new)")]
    private static partial void LogSyncProgress(ILogger logger, int newTickets);

    public async Task<int> ProcessOrderAsync(string orderId, CancellationToken ct)
    {
        var externalTickets = await ticketsCloud.FetchOrderTicketsAsync(orderId, ct);
        var roles = await LoadEventRolesAsync(ct);
        var items = externalTickets
            .Select(t =>
                (
                    Ticket: t,
                    Role: roles.GetValueOrDefault(t.EventId, UserRole.Visitor),
                    Refunded: false
                )
            )
            .ToList();

        var (newCount, _) = await CommitBatchAsync(items, ct);
        LogOrderProcessed(logger, orderId, newCount);
        return newCount;
    }

    public async Task<SyncTicketsResult> SyncAllAsync(CancellationToken ct, Guid? runId = null)
    {
        var roles = await LoadEventRolesAsync(ct);
        var refunded = new HashSet<RevokedExternalTicket>();
        await foreach (var item in ticketsCloud.FetchRevokedTicketsAsync(ct))
        {
            refunded.Add(item);
        }

        var previous = runId.HasValue
            ? await db
                .SyncRuns.Where(r => r.Id == runId)
                .Select(r => new SyncTicketsResult(r.NewTickets ?? 0, r.RevokedTickets ?? 0))
                .SingleAsync(ct)
            : new SyncTicketsResult(0, 0);
        var newCount = previous.NewTicketsCount;
        var revokedCount = previous.RevokedTicketsCount;
        var batch = new List<(ExternalTicket Ticket, UserRole Role, bool Refunded)>(
            CommitBatchSize
        );

        await foreach (var external in ticketsCloud.FetchAllTicketsAsync(ct))
        {
            var isRefunded = refunded.Contains(
                new RevokedExternalTicket(external.OrderId, external.ExternalId)
            );
            var role = roles.GetValueOrDefault(external.EventId, UserRole.Visitor);
            batch.Add((external, role, isRefunded));

            if (batch.Count >= CommitBatchSize)
            {
                var (batchNew, batchRevoked) = await CommitBatchAsync(batch, ct, runId);
                newCount += batchNew;
                revokedCount += batchRevoked;
                batch.Clear();
                LogSyncProgress(logger, newCount);
            }
        }

        if (batch.Count > 0)
        {
            var (batchNew, batchRevoked) = await CommitBatchAsync(batch, ct, runId);
            newCount += batchNew;
            revokedCount += batchRevoked;
            batch.Clear();
        }

        var priorRevocations = revokedCount;
        foreach (var item in refunded)
        {
            if (await RevokeTicketAsync(item, ct))
            {
                revokedCount++;
            }
        }

        await SaveTicketsAsync(runId, 0, revokedCount - priorRevocations, ct);
        return new SyncTicketsResult(newCount, revokedCount);
    }

    private async Task<(int NewCount, int RevokedCount)> CommitBatchAsync(
        List<(ExternalTicket Ticket, UserRole Role, bool Refunded)> items,
        CancellationToken ct,
        Guid? runId = null
    )
    {
        if (items.Count == 0)
        {
            return (0, 0);
        }

        var newCount = 0;
        var revokedCount = 0;
        foreach (var (external, role, refunded) in items)
        {
            if (await ImportTicketAsync(external, role, refunded, ct))
            {
                if (refunded)
                {
                    revokedCount++;
                }
                else
                {
                    newCount++;
                }
            }
        }

        try
        {
            await SaveTicketsAsync(runId, newCount, revokedCount, ct);
            db.ChangeTracker.Clear();
            return (newCount, revokedCount);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // A concurrent webhook or sync inserted a matching sale/barcode first; replay row-by-row.
            db.ChangeTracker.Clear();
            return await CommitIndividuallyAsync(items, runId, ct);
        }
    }

    private async Task<(int NewCount, int RevokedCount)> CommitIndividuallyAsync(
        List<(ExternalTicket Ticket, UserRole Role, bool Refunded)> items,
        Guid? runId,
        CancellationToken ct
    )
    {
        var newCount = 0;
        var revokedCount = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var (external, role, refunded) = items[i];
            var imported = await ImportTicketAsync(external, role, refunded, ct);
            if (!imported && !db.ChangeTracker.HasChanges())
            {
                continue;
            }

            try
            {
                await SaveTicketsAsync(
                    runId,
                    imported && !refunded ? 1 : 0,
                    imported && refunded ? 1 : 0,
                    ct
                );
                if (imported)
                {
                    if (refunded)
                    {
                        revokedCount++;
                    }
                    else
                    {
                        newCount++;
                    }
                }
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Race winner already inserted or backfilled this row.
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        db.ChangeTracker.Clear();
        return (newCount, revokedCount);
    }

    private async Task SaveTicketsAsync(Guid? runId, int added, int revoked, CancellationToken ct)
    {
        if (runId is null || (added == 0 && revoked == 0))
        {
            await db.SaveChangesAsync(ct);
            return;
        }
        // A replay skips existing tickets. Commit the counts with the batch that created them.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        var changed = await db
            .SyncRuns.Where(r => r.Id == runId && r.Status == SyncRunStatus.Running)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(r => r.NewTickets, r => (r.NewTickets ?? 0) + added)
                        .SetProperty(r => r.RevokedTickets, r => (r.RevokedTickets ?? 0) + revoked)
                        .SetProperty(r => r.UpdatedAt, clock.GetUtcNow()),
                ct
            );
        if (changed == 0)
        {
            throw new InvalidOperationException("The ticket sync is no longer active.");
        }
        await tx.CommitAsync(ct);
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public async Task<bool> ImportTicketAsync(
        ExternalTicket external,
        UserRole role,
        bool refunded,
        CancellationToken ct
    )
    {
        var existing = await db.Tickets.SingleOrDefaultAsync(
            t =>
                t.TicketscloudOrderId == external.OrderId
                && t.TicketscloudTicketId == external.ExternalId,
            ct
        );
        if (existing is not null)
        {
            return false;
        }

        var legacy = await db.Tickets.SingleOrDefaultAsync(t => t.Barcode == external.Barcode, ct);
        if (legacy is not null)
        {
            if (
                legacy.TicketscloudOrderId is null
                && string.Equals(
                    legacy.TicketscloudTicketId,
                    external.ExternalId,
                    StringComparison.Ordinal
                )
            )
            {
                legacy.TicketscloudOrderId = external.OrderId;
                legacy.UpdatedAt = clock.GetUtcNow();
            }
            else
            {
                LogBarcodeCollision(logger, legacy.Id);
            }

            return false;
        }

        // Also avoid duplicate pending inserts within the same SaveChanges batch.
        if (
            db.Tickets.Local.Any(t =>
                t.Barcode == external.Barcode
                || (
                    t.TicketscloudOrderId == external.OrderId
                    && t.TicketscloudTicketId == external.ExternalId
                )
            )
        )
        {
            return false;
        }

        var now = clock.GetUtcNow();
        var ticket = new TicketEntity
        {
            Id = Guid.CreateVersion7(),
            Barcode = external.Barcode,
            Role = UserRoles.ToWireValue(role),
            TicketscloudTicketId = external.ExternalId,
            TicketscloudOrderId = external.OrderId,
            RevokedAt = refunded ? now : null,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Tickets.Add(ticket);
        LogTicketAdded(logger, ticket.Id);
        return true;
    }

    public async Task<bool> RevokeTicketAsync(RevokedExternalTicket revoked, CancellationToken ct)
    {
        var ticket = await db.Tickets.SingleOrDefaultAsync(
            t =>
                t.TicketscloudOrderId == revoked.OrderId
                && t.TicketscloudTicketId == revoked.ExternalId,
            ct
        );
        if (ticket is null)
        {
            ticket = await db.Tickets.SingleOrDefaultAsync(
                t => t.TicketscloudTicketId == revoked.ExternalId && t.TicketscloudOrderId == null,
                ct
            );
        }

        if (ticket is null || ticket.RevokedAt is not null)
        {
            return false;
        }

        var now = clock.GetUtcNow();
        ticket.RevokedAt = now;
        ticket.UpdatedAt = now;
        LogTicketRevoked(logger, ticket.Id);
        return true;
    }

    private async Task<Dictionary<string, UserRole>> LoadEventRolesAsync(CancellationToken ct)
    {
        var json = await db
            .FestivalSettings.AsNoTracking()
            .Where(s => s.Id == FestivalSettingsEntity.SingletonId)
            .Select(s => s.TcloudEventRolesJson)
            .SingleOrDefaultAsync(ct);
        return TicketService.ParseEventRoles(json);
    }
}
