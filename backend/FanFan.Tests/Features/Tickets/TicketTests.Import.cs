using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Integrations.TicketsCloud;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class TicketTests
{
    [Fact]
    public async Task TicketImportBackfillsLegacyOrderIdAndSupportsResaleAndRevocation()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);

        var ticketId = "legacy-" + Guid.NewGuid().ToString("N")[..8];
        var legacyBarcode = "LEG-" + Guid.NewGuid().ToString("N")[..8];
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var importer = scope.ServiceProvider.GetRequiredService<TicketImportService>();

        db.Tickets.Add(
            new TicketEntity
            {
                Barcode = legacyBarcode,
                Role = "visitor",
                TicketscloudTicketId = ticketId,
                TicketscloudOrderId = null,
            }
        );
        await db.SaveChangesAsync();

        // Matching legacy barcode fills in the order id without duplicating.
        var addedLegacy = await importer.ImportTicketAsync(
            new ExternalTicket("ord-legacy", ticketId, legacyBarcode, "evt"),
            UserRole.Visitor,
            refunded: false,
            CancellationToken.None
        );
        Assert.False(addedLegacy);
        await db.SaveChangesAsync();

        // Resale of same ticket id under a new order with new barcode inserts a new row.
        var resaleBarcode = "RES-" + Guid.NewGuid().ToString("N")[..8];
        var addedResale = await importer.ImportTicketAsync(
            new ExternalTicket("ord-resale", ticketId, resaleBarcode, "evt"),
            UserRole.Participant,
            refunded: false,
            CancellationToken.None
        );
        Assert.True(addedResale);
        await db.SaveChangesAsync();

        // Revoking original sale does not revoke the resale.
        Assert.True(
            await importer.RevokeTicketAsync(
                new RevokedExternalTicket("ord-legacy", ticketId),
                CancellationToken.None
            )
        );
        await db.SaveChangesAsync();

        var legacyRow = await db.Tickets.SingleAsync(t => t.Barcode == legacyBarcode);
        var resaleRow = await db.Tickets.SingleAsync(t => t.Barcode == resaleBarcode);
        Assert.Equal("ord-legacy", legacyRow.TicketscloudOrderId);
        Assert.NotNull(legacyRow.RevokedAt);
        Assert.Null(resaleRow.RevokedAt);
    }

    [Fact]
    public async Task TicketImportSyncContinuesAndBackfillsLegacyAfterConcurrentDuplicateInsert()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var duplicateBarcode = "DUP-" + tag;
        var nextBarcode = "NXT-" + tag;
        var legacyBarcode = "LEG2-" + tag;
        var legacyTicketId = "leg2-tkt-" + tag;

        var fake = new ConcurrentDuplicateTicketsCloudClient(
            new ExternalTicket("race-ord-1-" + tag, "race-tkt-1-" + tag, duplicateBarcode, "evt"),
            new ExternalTicket("race-ord-2-" + tag, "race-tkt-2-" + tag, nextBarcode, "evt"),
            new ExternalTicket("race-ord-legacy-" + tag, legacyTicketId, legacyBarcode, "evt")
        );

        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root, fake);

        await using (var seedScope = app.Services.CreateAsyncScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            seedDb.Tickets.Add(
                new TicketEntity
                {
                    Barcode = legacyBarcode,
                    Role = "visitor",
                    TicketscloudTicketId = legacyTicketId,
                    TicketscloudOrderId = null,
                }
            );
            await seedDb.SaveChangesAsync();
        }

        // Insert the competing duplicate right before the batch SaveChanges commits to Postgres.
        var interceptor = new DuplicateRaceInterceptor(async () =>
        {
            await using var raceScope = app.Services.CreateAsyncScope();
            var raceDb = raceScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            raceDb.Tickets.Add(
                new TicketEntity
                {
                    Barcode = duplicateBarcode,
                    Role = "visitor",
                    TicketscloudOrderId = "race-ord-1-" + tag,
                    TicketscloudTicketId = "race-tkt-1-" + tag,
                }
            );
            await raceDb.SaveChangesAsync();
        });

        var options = new DbContextOptionsBuilder<FanFanDbContext>()
            .UseNpgsql(app.Services.GetRequiredService<Npgsql.NpgsqlDataSource>())
            .AddInterceptors(interceptor)
            .Options;

        await using var db = new FanFanDbContext(options);
        var importer = new TicketImportService(
            db,
            fake,
            TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TicketImportService>.Instance
        );
        var result = await importer.SyncAllAsync(CancellationToken.None);

        Assert.True(
            interceptor.Injected,
            "Interceptor should have fired before batch SaveChanges."
        );
        Assert.Equal(1, result.NewTicketsCount);
        Assert.Equal(1, await db.Tickets.CountAsync(t => t.Barcode == duplicateBarcode));
        Assert.Equal(1, await db.Tickets.CountAsync(t => t.Barcode == nextBarcode));
        var legacyRow = await db.Tickets.SingleAsync(t => t.Barcode == legacyBarcode);
        Assert.Equal("race-ord-legacy-" + tag, legacyRow.TicketscloudOrderId);
    }

    private sealed class DuplicateRaceInterceptor(Func<Task> injectAsync) : SaveChangesInterceptor
    {
        public bool Injected { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Injected)
            {
                Injected = true;
                await injectAsync();
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class ConcurrentDuplicateTicketsCloudClient(params ExternalTicket[] tickets)
        : ITicketsCloudClient
    {
        public async IAsyncEnumerable<ExternalTicket> FetchAllTicketsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct
        )
        {
            await Task.Yield();
            foreach (var ticket in tickets)
            {
                yield return ticket;
            }
        }

        public IAsyncEnumerable<RevokedExternalTicket> FetchRevokedTicketsAsync(
            CancellationToken ct
        ) => AsyncEnumerable.Empty<RevokedExternalTicket>();

        public Task<IReadOnlyList<ExternalTicket>> FetchOrderTicketsAsync(
            string orderId,
            CancellationToken ct
        ) => Task.FromResult<IReadOnlyList<ExternalTicket>>([]);
    }
}
