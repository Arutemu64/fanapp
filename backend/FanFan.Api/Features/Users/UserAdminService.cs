using System.Globalization;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Users;

public sealed partial class UserAdminService(
    FanFanDbContext db,
    CurrentUserProvider currentUser,
    TimeProvider clock,
    ILogger<UserAdminService> logger
)
{
    [LoggerMessage(
        1,
        LogLevel.Information,
        "User {UserId} role changed from {PreviousRole} to {Role} by {ActorId}"
    )]
    private static partial void LogRoleChanged(
        ILogger logger,
        Guid userId,
        Guid actorId,
        string previousRole,
        string role
    );

    [LoggerMessage(
        2,
        LogLevel.Information,
        "Permission {Permission} granted to {UserId} by {ActorId}"
    )]
    private static partial void LogPermissionGranted(
        ILogger logger,
        Guid userId,
        Guid actorId,
        string permission
    );

    [LoggerMessage(
        3,
        LogLevel.Information,
        "Permission {Permission} revoked from {UserId} by {ActorId}"
    )]
    private static partial void LogPermissionRevoked(
        ILogger logger,
        Guid userId,
        Guid actorId,
        string permission
    );

    [LoggerMessage(4, LogLevel.Information, "Ticket unlinked from {UserId} by {ActorId}")]
    private static partial void LogTicketUnlinked(ILogger logger, Guid userId, Guid actorId);

    public async Task<ListUsersResponse> ListAsync(
        int limit,
        string? cursor,
        string? q,
        UserRole? role,
        bool? hasTicket,
        CancellationToken ct
    )
    {
        KeysetCursor.ValidatePageQuery(limit, cursor, q);

        var query = db.Users.AsNoTracking();
        if (role.HasValue)
        {
            var roleWire = UserRoles.ToWireValue(role.Value);
            query = query.Where(u => u.Role == roleWire);
        }

        if (hasTicket == true)
        {
            query = query.Where(u => u.Ticket != null);
        }
        else if (hasTicket == false)
        {
            query = query.Where(u => u.Ticket == null);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = KeysetCursor.EscapeLikePattern(q);
            query = query.Where(u =>
                EF.Functions.ILike(u.Username, pattern, "\\")
                || (u.Email != null && EF.Functions.ILike(u.Email, pattern, "\\"))
                || (u.Ticket != null && EF.Functions.ILike(u.Ticket.Barcode, pattern, "\\"))
            );
        }

        var countQuery = query;
        if (cursor is not null)
        {
            var after = KeysetCursor.Decode(cursor);
            query = query.Where(u =>
                EF.Functions.LessThan(
                    ValueTuple.Create(u.CreatedAt, u.Id),
                    ValueTuple.Create(after.T, after.Id)
                )
            );
        }

        var rows = await query
            .OrderByDescending(u => u.CreatedAt)
            .ThenByDescending(u => u.Id)
            .Take(limit + 1)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.Role,
                u.Email,
                u.AvatarSeed,
                TicketBarcode = u.Ticket == null ? null : u.Ticket.Barcode,
                u.CreatedAt,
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
                var parsedRole = UserRoles.TryParse(r.Role, out var parsed)
                    ? parsed
                    : UserRole.Visitor;
                return new UserListItemResponse(
                    r.Id,
                    r.Username,
                    parsedRole,
                    r.Email,
                    r.AvatarSeed,
                    r.TicketBarcode,
                    r.CreatedAt
                );
            })
            .ToList();

        return new ListUsersResponse(items, total, nextCursor);
    }

    public async Task<UserDetailsResponse> GetAsync(Guid userId, CancellationToken ct)
    {
        var user = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.Role,
                u.Email,
                u.AvatarSeed,
                TicketBarcode = u.Ticket == null ? null : u.Ticket.Barcode,
                u.CreatedAt,
                SocialLinks = u
                    .SocialIdentities.OrderBy(s => s.Provider)
                    .Select(s => new { s.Provider, s.ProviderUserId })
                    .ToList(),
                Permissions = u
                    .Permissions.OrderBy(p => p.Permission)
                    .Select(p => p.Permission)
                    .ToList(),
            })
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var parsedRole = UserRoles.TryParse(user.Role, out var role) ? role : UserRole.Visitor;
        var socialLinks = new List<UserSocialLinkResponse>(user.SocialLinks.Count);
        foreach (var link in user.SocialLinks)
        {
            if (SocialProvidersCatalog.TryParse(link.Provider, out var provider))
            {
                socialLinks.Add(
                    new UserSocialLinkResponse(
                        provider,
                        link.ProviderUserId.ToString(CultureInfo.InvariantCulture)
                    )
                );
            }
        }

        var permissions = new List<PermissionGrant>(user.Permissions.Count);
        foreach (var rawPermission in user.Permissions)
        {
            if (Permissions.TryParse(rawPermission, out var permission))
            {
                permissions.Add(permission);
            }
        }

        return new UserDetailsResponse(
            user.Id,
            user.Username,
            parsedRole,
            user.Email,
            user.AvatarSeed,
            user.TicketBarcode,
            user.CreatedAt,
            socialLinks,
            permissions
        );
    }

    public async Task SetRoleAsync(Guid userId, UserRole role, CancellationToken ct)
    {
        var actorId = currentUser.RequireId();
        if (userId == actorId)
        {
            throw new ConstraintViolationException(ErrorCodes.CannotChangeOwnAccess);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var previousRole = user.Role;
        var nextRole = UserRoles.ToWireValue(role);
        user.Role = nextRole;
        user.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        LogRoleChanged(logger, userId, actorId, previousRole, nextRole);
    }

    public async Task SetPermissionAsync(
        Guid userId,
        PermissionGrant permission,
        bool granted,
        CancellationToken ct
    )
    {
        var actorId = currentUser.RequireId();
        if (permission == PermissionGrant.Wildcard)
        {
            throw new ConstraintViolationException(ErrorCodes.PermissionNotAssignable);
        }

        if (userId == actorId)
        {
            throw new ConstraintViolationException(ErrorCodes.CannotChangeOwnAccess);
        }

        var permissionWire = Permissions.ToWireValue(permission);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var exists = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .AnyAsync(ct);
        if (!exists)
        {
            throw new NotFoundException(ErrorCodes.UserNotFound);
        }

        var existing = await db.UserPermissions.SingleOrDefaultAsync(
            p => p.UserId == userId && p.Permission == permissionWire,
            ct
        );
        if (granted && existing is null)
        {
            db.UserPermissions.Add(
                new UserPermissionEntity
                {
                    UserId = userId,
                    Permission = permissionWire,
                    CreatedAt = clock.GetUtcNow(),
                }
            );
        }
        else if (!granted && existing is not null)
        {
            db.UserPermissions.Remove(existing);
        }
        else
        {
            return;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (granted)
        {
            LogPermissionGranted(logger, userId, actorId, permissionWire);
        }
        else
        {
            LogPermissionRevoked(logger, userId, actorId, permissionWire);
        }
    }

    public async Task UnlinkTicketAsync(Guid userId, CancellationToken ct)
    {
        var actorId = currentUser.RequireId();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ticket = await db
            .Tickets.FromSql(
                $"SELECT * FROM \"Tickets\" WHERE \"UsedByUserId\" = {userId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct);
        if (ticket is not null)
        {
            ticket.UsedByUserId = null;
            ticket.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        await db.Votes.Where(v => v.UserId == userId).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        LogTicketUnlinked(logger, userId, actorId);
    }
}
