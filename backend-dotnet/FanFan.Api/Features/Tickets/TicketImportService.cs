using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.TicketsCloud;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Tickets;

public sealed record SyncTicketsResult(int NewTicketsCount, int RevokedTicketsCount);

public sealed partial class TicketImportService(
    FanFanDbContext db,
    ITicketsCloudClient ticketsCloud,
    TimeProvider clock,
    ILogger<TicketImportService> logger)
{
    private const int CommitBatchSize = 200;

    [LoggerMessage(1, LogLevel.Warning, "Imported barcode already belongs to another ticket {TicketId}")]
    private static partial void LogBarcodeCollision(ILogger logger, Guid ticketId);

    [LoggerMessage(2, LogLevel.Information, "Imported ticket {TicketId}")]
    private static partial void LogTicketAdded(ILogger logger, Guid ticketId);

    [LoggerMessage(3, LogLevel.Information, "Revoked ticket {TicketId}")]
    private static partial void LogTicketRevoked(ILogger logger, Guid ticketId);

    [LoggerMessage(4, LogLevel.Information, "TicketsCloud order {OrderId} processed ({NewTickets} new)")]
    private static partial void LogOrderProcessed(ILogger logger, string orderId, int newTickets);

    [LoggerMessage(5, LogLevel.Information, "TicketsCloud sync progress ({NewTickets} new)")]
    private static partial void LogSyncProgress(ILogger logger, int newTickets);

    public async Task<int> ProcessOrderAsync(string orderId, CancellationToken ct)
    {
        var externalTickets = await ticketsCloud.FetchOrderTicketsAsync(orderId, ct);
        var roles = await LoadEventRolesAsync(ct);
        var newCount = 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var external in externalTickets)
        {
            var role = roles.GetValueOrDefault(external.EventId, UserRole.Visitor);
            if (await ImportTicketAsync(external, role, refunded: false, ct))
            {
                newCount++;
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        LogOrderProcessed(logger, orderId, newCount);
        return newCount;
    }

    public async Task<SyncTicketsResult> SyncAllAsync(CancellationToken ct)
    {
        var roles = await LoadEventRolesAsync(ct);
        var refunded = new HashSet<RevokedExternalTicket>();
        await foreach (var item in ticketsCloud.FetchRevokedTicketsAsync(ct))
        {
            refunded.Add(item);
        }

        var newCount = 0;
        var revokedCount = 0;
        var seenSinceCommit = 0;

        await foreach (var external in ticketsCloud.FetchAllTicketsAsync(ct))
        {
            var isRefunded = refunded.Contains(new RevokedExternalTicket(external.OrderId, external.ExternalId));
            var role = roles.GetValueOrDefault(external.EventId, UserRole.Visitor);
            var imported = await ImportTicketAsync(external, role, isRefunded, ct);
            if (imported && isRefunded)
            {
                revokedCount++;
            }
            else if (imported)
            {
                newCount++;
            }

            seenSinceCommit++;
            if (seenSinceCommit >= CommitBatchSize)
            {
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                seenSinceCommit = 0;
                LogSyncProgress(logger, newCount);
            }
        }

        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        foreach (var item in refunded)
        {
            if (await RevokeTicketAsync(item, ct))
            {
                revokedCount++;
            }
        }

        await db.SaveChangesAsync(ct);
        return new SyncTicketsResult(newCount, revokedCount);
    }

    public async Task<bool> ImportTicketAsync(
        ExternalTicket external,
        UserRole role,
        bool refunded,
        CancellationToken ct)
    {
        var existing = await db.Tickets
            .SingleOrDefaultAsync(t =>
                t.TicketscloudOrderId == external.OrderId &&
                t.TicketscloudTicketId == external.ExternalId, ct);
        if (existing is not null)
        {
            return false;
        }

        var legacy = await db.Tickets
            .SingleOrDefaultAsync(t => t.Barcode == external.Barcode, ct);
        if (legacy is not null)
        {
            if (legacy.TicketscloudOrderId is null &&
                string.Equals(legacy.TicketscloudTicketId, external.ExternalId, StringComparison.Ordinal))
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
        if (db.Tickets.Local.Any(t =>
                t.Barcode == external.Barcode ||
                (t.TicketscloudOrderId == external.OrderId && t.TicketscloudTicketId == external.ExternalId)))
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
        var ticket = await db.Tickets
            .SingleOrDefaultAsync(t =>
                t.TicketscloudOrderId == revoked.OrderId &&
                t.TicketscloudTicketId == revoked.ExternalId, ct);
        if (ticket is null)
        {
            ticket = await db.Tickets
                .SingleOrDefaultAsync(t =>
                    t.TicketscloudTicketId == revoked.ExternalId &&
                    t.TicketscloudOrderId == null, ct);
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
        var json = await db.AppSettings
            .AsNoTracking()
            .Where(s => s.Id == AppSettingsEntity.SingletonId)
            .Select(s => s.TcloudEventRolesJson)
            .SingleOrDefaultAsync(ct);
        return TicketService.ParseEventRoles(json);
    }
}
