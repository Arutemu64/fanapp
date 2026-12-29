using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class TicketTests
{
    [Fact]
    public async Task TicketEndpointsEnforceAuthAndTicketsManagePermission()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        using var anonymous = app.CreateClient();
        var (visitor, _) = await SignInAsync(app);
        using var _v = visitor;

        await ExpectErrorAsync(
            await anonymous.GetAsync("/tickets"),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );
        await ExpectErrorAsync(
            await anonymous.PostAsJsonAsync("/me/ticket", new { barcode = "FAN-AAAAAA" }),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );

        await ExpectErrorAsync(
            await visitor.GetAsync("/tickets"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batchId = Guid.CreateVersion7(),
                    role = "participant",
                    amount = 1,
                }
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.GetAsync("/tickets/tcloud-event-roles"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.PutAsJsonAsync(
                "/tickets/tcloud-event-roles",
                new { eventRoles = Array.Empty<object>() }
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
    }

    [Theory]
    [InlineData(1, false, 2, HttpStatusCode.Created)]
    [InlineData(5, false, 5, HttpStatusCode.InternalServerError)]
    [InlineData(1, true, 1, HttpStatusCode.InternalServerError)]
    public async Task BatchRetriesOnlyBarcodeCollisionsAndRollsBackFailedAttempts(
        int failures,
        bool duplicateVendorId,
        int expectedAttempts,
        HttpStatusCode expectedStatus
    )
    {
        await using var root = await database.CreateAppAsync();
        var collision = new TicketCollisionInterceptor(failures, duplicateVendorId);
        await using var app = root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.ConfigureDbContext<FanFanDbContext>(o => o.AddInterceptors(collision))
            )
        );
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var _manager = manager;
        var batchId = Guid.CreateVersion7();
        using var response = await manager.PostAsJsonAsync(
            "/ticket-batches",
            new
            {
                batchId,
                role = "participant",
                amount = 2,
            }
        );
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(expectedAttempts, collision.Attempts);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        if (expectedStatus != HttpStatusCode.Created)
        {
            Assert.False(await db.TicketBatches.AnyAsync());
            Assert.False(await db.Tickets.AnyAsync());
            return;
        }

        Assert.Equal(batchId, (await db.TicketBatches.SingleAsync()).Id);
        var tickets = await db.Tickets.ToListAsync();
        Assert.Equal(2, tickets.Count);
        Assert.All(tickets, ticket => Assert.Equal(batchId, ticket.BatchId));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            tickets.Select(t => t.Barcode).Order(StringComparer.Ordinal),
            body.GetProperty("barcodes").EnumerateArray().Select(b => b.GetString()!),
            StringComparer.Ordinal
        );
    }

    private sealed class TicketCollisionInterceptor(int failures, bool duplicateVendorId)
        : SaveChangesInterceptor
    {
        public int Attempts { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            var tickets = eventData
                .Context!.ChangeTracker.Entries<TicketEntity>()
                .Where(e => e.State == EntityState.Added)
                .Select(e => e.Entity)
                .ToList();
            if (tickets.Count == 0)
            {
                return ValueTask.FromResult(result);
            }

            Attempts++;
            if (Attempts <= failures)
            {
                if (duplicateVendorId)
                {
                    foreach (var ticket in tickets)
                    {
                        ticket.TicketscloudOrderId = "order";
                        ticket.TicketscloudTicketId = "ticket";
                    }
                }
                else
                {
                    tickets[1].Barcode = tickets[0].Barcode;
                }
            }

            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task BatchGenerationIsIdempotentAndRejectsNonUuid7OrConflicts()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        var (otherManager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var _m1 = manager;
        using var _m2 = otherManager;

        await ExpectErrorAsync(
            await manager.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batchId = Guid.NewGuid(),
                    role = "participant",
                    amount = 2,
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.ValidationError
        );

        var batchId = Guid.CreateVersion7();
        using var created = await manager.PostAsJsonAsync(
            "/ticket-batches",
            new
            {
                batchId = batchId,
                role = "participant",
                amount = 3,
            }
        );
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var firstBody = await created.Content.ReadFromJsonAsync<JsonElement>();
        var firstBarcodes = firstBody
            .GetProperty("barcodes")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToList();
        Assert.Equal(3, firstBarcodes.Count);
        Assert.All(firstBarcodes, b => Assert.StartsWith("FAN-", b, StringComparison.Ordinal));

        using var replay = await manager.PostAsJsonAsync(
            "/ticket-batches",
            new
            {
                batchId = batchId,
                role = "participant",
                amount = 3,
            }
        );
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var replayBarcodes = (await replay.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("barcodes")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToList();
        Assert.Equal(firstBarcodes, replayBarcodes);

        await ExpectErrorAsync(
            await manager.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batchId = batchId,
                    role = "volunteer",
                    amount = 3,
                }
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketBatchAlreadyExists
        );

        await ExpectErrorAsync(
            await otherManager.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batchId = batchId,
                    role = "participant",
                    amount = 3,
                }
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketBatchAlreadyExists
        );
    }

    [Fact]
    public async Task ConcurrentIdenticalBatchReplayReturnsWinningBarcodes()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (manager, managerId) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var _m = manager;

        var batchId = Guid.CreateVersion7();
        string[] winningBarcodes = ["FAN-RACE03", "FAN-RACE01", "FAN-RACE02"];
        using var response = await PostWhileBatchCommitRacesAsync(
            app,
            manager,
            new BatchSeed(batchId, managerId, "participant", winningBarcodes),
            requestedRole: "participant",
            requestedAmount: winningBarcodes.Length
        );

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var returnedBarcodes = body.GetProperty("barcodes")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToList();
        Assert.Equal(["FAN-RACE01", "FAN-RACE02", "FAN-RACE03"], returnedBarcodes);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var storedBarcodes = await db
            .Tickets.AsNoTracking()
            .Where(t => t.BatchId == batchId)
            .OrderBy(t => t.Barcode)
            .Select(t => t.Barcode)
            .ToListAsync();
        Assert.Equal(["FAN-RACE01", "FAN-RACE02", "FAN-RACE03"], storedBarcodes);
    }

    [Fact]
    public async Task ConcurrentConflictingBatchReturnsConflict()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (manager, managerId) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        var (otherManager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var _m1 = manager;
        using var _m2 = otherManager;

        var roleMismatchBatchId = Guid.CreateVersion7();
        await ExpectErrorAsync(
            await PostWhileBatchCommitRacesAsync(
                app,
                manager,
                new BatchSeed(
                    roleMismatchBatchId,
                    managerId,
                    "participant",
                    ["FAN-CONF01", "FAN-CONF02"]
                ),
                requestedRole: "volunteer",
                requestedAmount: 2
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketBatchAlreadyExists
        );

        var amountMismatchBatchId = Guid.CreateVersion7();
        await ExpectErrorAsync(
            await PostWhileBatchCommitRacesAsync(
                app,
                manager,
                new BatchSeed(
                    amountMismatchBatchId,
                    managerId,
                    "participant",
                    ["FAN-CONF03", "FAN-CONF04"]
                ),
                requestedRole: "participant",
                requestedAmount: 3
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketBatchAlreadyExists
        );

        var actorMismatchBatchId = Guid.CreateVersion7();
        await ExpectErrorAsync(
            await PostWhileBatchCommitRacesAsync(
                app,
                otherManager,
                new BatchSeed(
                    actorMismatchBatchId,
                    managerId,
                    "participant",
                    ["FAN-CONF05", "FAN-CONF06"]
                ),
                requestedRole: "participant",
                requestedAmount: 2
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketBatchAlreadyExists
        );
    }

    private sealed record BatchSeed(Guid Id, Guid IssuerId, string Role, string[] Barcodes);

    private static async Task<HttpResponseMessage> PostWhileBatchCommitRacesAsync(
        WebApplicationFactory<Program> app,
        HttpClient client,
        BatchSeed committed,
        string requestedRole,
        int requestedAmount
    )
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTimeOffset.UtcNow;

        db.TicketBatches.Add(
            new TicketBatchEntity
            {
                Id = committed.Id,
                Role = committed.Role,
                Amount = committed.Barcodes.Length,
                IssuedByUserId = committed.IssuerId,
            }
        );
        db.Tickets.AddRange(
            committed.Barcodes.Select(code => new TicketEntity
            {
                Id = Guid.CreateVersion7(),
                Barcode = code,
                Role = committed.Role,
                IssuedByUserId = committed.IssuerId,
                BatchId = committed.Id,
                CreatedAt = now,
                UpdatedAt = now,
            })
        );
        await db.SaveChangesAsync();

        // Keep tx uncommitted so the HTTP request passes its pre-check and blocks on PK_TicketBatches.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var requestTask = client.PostAsJsonAsync(
            "/ticket-batches",
            new
            {
                batchId = committed.Id,
                role = requestedRole,
                amount = requestedAmount,
            },
            cts.Token
        );

        await PostgresLocks.WaitForBlockAsync(db, requestTask, cts.Token);
        await tx.CommitAsync(cts.Token);
        return await requestTask;
    }

    [Fact]
    public async Task ListTicketsSearchesEscapedLikeAndPaginates()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var _m = manager;

        var prefix = "SRCH_" + Guid.NewGuid().ToString("N")[..6];
        var baseTime = DateTimeOffset.UtcNow;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.Tickets.AddRange(
                new TicketEntity
                {
                    Barcode = prefix + "-1",
                    Role = "visitor",
                    CreatedAt = baseTime.AddSeconds(1),
                },
                new TicketEntity
                {
                    Barcode = prefix + "-2",
                    Role = "participant",
                    CreatedAt = baseTime.AddSeconds(2),
                },
                new TicketEntity
                {
                    Barcode = prefix + "-3",
                    Role = "volunteer",
                    CreatedAt = baseTime.AddSeconds(3),
                }
            );
            await db.SaveChangesAsync();
        }

        var page1 = await manager.GetFromJsonAsync<JsonElement>(
            $"/tickets?q={Uri.EscapeDataString(prefix)}&limit=2"
        );
        Assert.Equal(3, page1.GetProperty("total").GetInt32());
        var items1 = page1.GetProperty("tickets").EnumerateArray().ToList();
        Assert.Equal(2, items1.Count);
        Assert.Equal(prefix + "-3", items1[0].GetProperty("barcode").GetString());
        Assert.Equal(prefix + "-2", items1[1].GetProperty("barcode").GetString());
        var cursor = page1.GetProperty("nextCursor").GetString();
        Assert.NotNull(cursor);

        var page2 = await manager.GetFromJsonAsync<JsonElement>(
            $"/tickets?q={Uri.EscapeDataString(prefix)}&limit=2&cursor={Uri.EscapeDataString(cursor!)}"
        );
        var items2 = page2.GetProperty("tickets").EnumerateArray().ToList();
        Assert.Single(items2);
        Assert.Equal(prefix + "-1", items2[0].GetProperty("barcode").GetString());
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);

        // Underscore in search is escaped and must not match arbitrary character.
        var nonMatch = await manager.GetFromJsonAsync<JsonElement>(
            $"/tickets?q={Uri.EscapeDataString(prefix.Replace('_', 'X'))}"
        );
        Assert.Equal(0, nonMatch.GetProperty("total").GetInt32());
    }
}
