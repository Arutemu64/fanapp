using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FanFan.Api.Features.Tickets;

public sealed partial class TicketService(
    FanFanDbContext db,
    CurrentUserProvider currentUser,
    IOptions<FanFanOptions> options,
    TimeProvider clock,
    ILogger<TicketService> logger
)
{
    private const int MaxBarcodeAttempts = 5;

    [LoggerMessage(1, LogLevel.Information, "Ticket batch {BatchId} replayed for user {ActorId}")]
    private static partial void LogBatchReplayed(ILogger logger, Guid batchId, Guid actorId);

    [LoggerMessage(
        2,
        LogLevel.Information,
        "Generated {Amount} tickets in batch {BatchId} with role {Role} for user {ActorId}"
    )]
    private static partial void LogBatchCreated(
        ILogger logger,
        Guid batchId,
        Guid actorId,
        string role,
        int amount
    );

    [LoggerMessage(3, LogLevel.Information, "Ticket {TicketId} linked to user {ActorId}")]
    private static partial void LogTicketLinked(ILogger logger, Guid ticketId, Guid actorId);

    [LoggerMessage(
        4,
        LogLevel.Information,
        "TicketsCloud event roles updated ({Count} events) by user {ActorId}"
    )]
    private static partial void LogEventRolesUpdated(ILogger logger, Guid actorId, int count);

    public async Task LinkAsync(LinkTicketRequest input, CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var barcode = input.Barcode.Trim();
        var normalized = TicketBarcode.Normalize(barcode);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var ticket = await db
            .Tickets.FromSql($"SELECT * FROM \"Tickets\" WHERE \"Barcode\" = {barcode} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (ticket is null && !string.Equals(normalized, barcode, StringComparison.Ordinal))
        {
            ticket = await db
                .Tickets.FromSql(
                    $"SELECT * FROM \"Tickets\" WHERE \"Barcode\" = {normalized} FOR UPDATE"
                )
                .SingleOrDefaultAsync(ct);
        }

        if (ticket is null)
        {
            throw new NotFoundException(ErrorCodes.TicketNotFound);
        }

        var hasExisting = await db
            .Tickets.FromSql(
                $"SELECT * FROM \"Tickets\" WHERE \"UsedByUserId\" = {userId} FOR UPDATE"
            )
            .AnyAsync(ct);
        if (hasExisting)
        {
            throw new ConflictException(ErrorCodes.UserAlreadyHasTicketLinked);
        }

        if (ticket.RevokedAt is not null)
        {
            throw new ConflictException(ErrorCodes.TicketRevoked);
        }

        if (ticket.UsedByUserId is not null)
        {
            throw new ConflictException(ErrorCodes.TicketAlreadyUsed);
        }

        var now = clock.GetUtcNow();
        user.Role = ticket.Role;
        user.UpdatedAt = now;
        ticket.UsedByUserId = userId;
        ticket.UpdatedAt = now;

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
                && pg.ConstraintName?.Contains("UsedByUserId", StringComparison.OrdinalIgnoreCase)
                    == true
            )
        {
            throw new ConflictException(ErrorCodes.UserAlreadyHasTicketLinked);
        }

        LogTicketLinked(logger, ticket.Id, userId);
    }

    public async Task<GenerateTicketsResponse> GenerateBatchAsync(
        GenerateTicketsRequest input,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        var roleWire = UserRoles.ToWireValue(input.Role);

        var existing = await LoadBatchAsync(input.BatchId, ct);
        if (existing is not null)
        {
            return VerifyBatchReplay(existing, userId, roleWire, input.Amount);
        }

        var now = clock.GetUtcNow();
        var barcodes = GenerateUniqueBarcodes(input.Amount);
        barcodes.Sort(StringComparer.Ordinal);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        for (var attempt = 1; attempt <= MaxBarcodeAttempts; attempt++)
        {
            var savepoint = $"ticket_batch_{attempt}";
            await tx.CreateSavepointAsync(savepoint, ct);

            var batch = new TicketBatchEntity
            {
                Id = input.BatchId,
                Role = roleWire,
                Amount = input.Amount,
                IssuedByUserId = userId,
            };
            var tickets = barcodes
                .Select(code => new TicketEntity
                {
                    Id = Guid.CreateVersion7(),
                    Barcode = code,
                    Role = roleWire,
                    IssuedByUserId = userId,
                    BatchId = input.BatchId,
                    CreatedAt = now,
                    UpdatedAt = now,
                })
                .ToList();

            db.TicketBatches.Add(batch);
            db.Tickets.AddRange(tickets);

            try
            {
                await db.SaveChangesAsync(ct);
                await tx.ReleaseSavepointAsync(savepoint, ct);
                await tx.CommitAsync(ct);
                LogBatchCreated(logger, batch.Id, userId, roleWire, input.Amount);
                return new GenerateTicketsResponse(barcodes);
            }
            catch (DbUpdateException ex)
                when (ex.InnerException
                        is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
                )
            {
                if (string.Equals(pg.ConstraintName, "PK_TicketBatches", StringComparison.Ordinal))
                {
                    await tx.RollbackAsync(ct);
                    db.ChangeTracker.Clear();

                    var raced = await LoadBatchAsync(input.BatchId, ct);
                    if (raced is not null)
                    {
                        return VerifyBatchReplay(raced, userId, roleWire, input.Amount);
                    }

                    throw new ConflictException(ErrorCodes.TicketBatchAlreadyExists);
                }

                await tx.RollbackToSavepointAsync(savepoint, ct);
                db.ChangeTracker.Clear();

                if (
                    pg.ConstraintName?.Contains("Barcode", StringComparison.OrdinalIgnoreCase)
                        != true
                    || attempt == MaxBarcodeAttempts
                )
                {
                    throw;
                }

                barcodes = GenerateUniqueBarcodes(input.Amount);
                barcodes.Sort(StringComparer.Ordinal);
            }
        }

        throw new InvalidOperationException("Failed to generate unique ticket barcodes.");
    }

    private Task<TicketBatchEntity?> LoadBatchAsync(Guid batchId, CancellationToken ct) =>
        db
            .TicketBatches.AsNoTracking()
            .Include(b => b.Tickets)
            .SingleOrDefaultAsync(b => b.Id == batchId, ct);

    private GenerateTicketsResponse VerifyBatchReplay(
        TicketBatchEntity existing,
        Guid userId,
        string roleWire,
        int amount
    )
    {
        if (
            existing.IssuedByUserId != userId
            || !string.Equals(existing.Role, roleWire, StringComparison.Ordinal)
            || existing.Amount != amount
        )
        {
            throw new ConflictException(ErrorCodes.TicketBatchAlreadyExists);
        }

        LogBatchReplayed(logger, existing.Id, userId);
        return new GenerateTicketsResponse(
            existing.Tickets.Select(t => t.Barcode).Order(StringComparer.Ordinal).ToList()
        );
    }

    public async Task<ListTicketsResponse> ListAsync(
        int limit,
        string? cursor,
        string? q,
        CancellationToken ct
    )
    {
        KeysetCursor.ValidatePageQuery(limit, cursor, q);

        var query = db.Tickets.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = KeysetCursor.EscapeLikePattern(q);
            query = query.Where(t => EF.Functions.ILike(t.Barcode, pattern, "\\"));
        }

        var countQuery = query;
        if (cursor is not null)
        {
            var after = KeysetCursor.Decode(cursor);
            query = query.Where(t =>
                EF.Functions.LessThan(
                    ValueTuple.Create(t.CreatedAt, t.Id),
                    ValueTuple.Create(after.T, after.Id)
                )
            );
        }

        var rows = await query
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Take(limit + 1)
            .Select(t => new
            {
                t.Id,
                t.Barcode,
                t.Role,
                UsedBy = t.UsedByUser == null
                    ? null
                    : new UserRefResponse(t.UsedByUser.Id, t.UsedByUser.Username),
                FromTicketscloud = t.TicketscloudTicketId != null,
                t.RevokedAt,
                t.CreatedAt,
            })
            .ToListAsync(ct);

        string? nextCursor = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(limit);
            var last = rows[^1];
            nextCursor = KeysetCursor.Encode(last.CreatedAt, last.Id);
        }

        var total = await countQuery.CountAsync(ct);
        var items = rows.Select(r =>
            {
                var role = UserRoles.TryParse(r.Role, out var parsed) ? parsed : UserRole.Visitor;
                return new TicketListItemResponse(
                    r.Id,
                    r.Barcode,
                    role,
                    r.UsedBy,
                    r.FromTicketscloud,
                    r.RevokedAt,
                    r.CreatedAt
                );
            })
            .ToList();

        return new ListTicketsResponse(items, total, nextCursor);
    }

    public async Task<TCloudEventRolesResponse> GetTCloudEventRolesAsync(CancellationToken ct)
    {
        var settings = await db
            .FestivalSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == FestivalSettingsEntity.SingletonId, ct)
            ?? throw new NotFoundException(ErrorCodes.AppSettingsNotFound);

        var roles = ParseEventRoles(settings.TcloudEventRolesJson)
            .Select(kvp => new TCloudEventRoleResponse { EventId = kvp.Key, Role = kvp.Value })
            .ToList();

        return new TCloudEventRolesResponse(options.Value.Tcloud.IsConfigured, roles);
    }

    public async Task SetTCloudEventRolesAsync(
        SetTCloudEventRolesRequest input,
        CancellationToken ct
    )
    {
        var actorId = currentUser.RequireId();
        var cleaned = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in input.EventRoles)
        {
            var eventId = entry.EventId.Trim();
            if (eventId.Length == 0)
            {
                throw new ConstraintViolationException(ErrorCodes.InvalidTcloudEventId);
            }

            cleaned[eventId] = UserRoles.ToWireValue(entry.Role);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var settings = await db
            .FestivalSettings.FromSql(
                $"SELECT * FROM app_settings WHERE id = {FestivalSettingsEntity.SingletonId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.AppSettingsNotFound);

        settings.TcloudEventRolesJson = JsonSerializer.Serialize(
            cleaned,
            FanFanJson.DefaultOptions
        );
        settings.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        LogEventRolesUpdated(logger, actorId, cleaned.Count);
    }

    internal static Dictionary<string, UserRole> ParseEventRoles(string? json)
    {
        var result = new Dictionary<string, UserRole>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(
            json,
            FanFanJson.DefaultOptions
        );
        if (raw is null)
        {
            return result;
        }

        foreach (var (eventId, roleWire) in raw)
        {
            if (UserRoles.TryParse(roleWire, out var role))
            {
                result[eventId] = role;
            }
        }

        return result;
    }

    private static List<string> GenerateUniqueBarcodes(int amount)
    {
        var seen = new HashSet<string>(amount, StringComparer.Ordinal);
        var list = new List<string>(amount);
        while (list.Count < amount)
        {
            var barcode = TicketBarcode.Generate();
            if (seen.Add(barcode))
            {
                list.Add(barcode);
            }
        }

        return list;
    }
}
