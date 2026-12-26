using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class TicketTests
{
    [Fact]
    public async Task LinkTicketNormalizesCrockfordElevatesRoleAndPopulatesCurrentUser()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        var (visitor, _) = await SignInAsync(app, "visitor");
        var (secondVisitor, _) = await SignInAsync(app, "visitor");
        using var _m = manager;
        using var _v1 = visitor;
        using var _v2 = secondVisitor;

        var barcode = "FAN-01ABCD";
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.Tickets.Add(new TicketEntity { Barcode = barcode, Role = "participant" });
            db.Tickets.Add(
                new TicketEntity
                {
                    Barcode = "REVOKED-1",
                    Role = "volunteer",
                    RevokedAt = DateTimeOffset.UtcNow,
                }
            );
            await db.SaveChangesAsync();
        }

        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync("/me/ticket", new { barcode = "DOES-NOT-EXIST" }),
            HttpStatusCode.NotFound,
            ErrorCodes.TicketNotFound
        );

        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync("/me/ticket", new { barcode = "REVOKED-1" }),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketRevoked
        );

        // Lowercase + O/I confusables fold to 0/1 for FAN- codes.
        using var linked = await visitor.PostAsJsonAsync(
            "/me/ticket",
            new { barcode = "  fan-oiabcd  " }
        );
        Assert.Equal(HttpStatusCode.NoContent, linked.StatusCode);

        var me = await visitor.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal("participant", me.GetProperty("role").GetString());
        Assert.Equal(barcode, me.GetProperty("ticket").GetProperty("barcode").GetString());
        Assert.Equal("participant", me.GetProperty("ticket").GetProperty("role").GetString());

        await ExpectErrorAsync(
            await secondVisitor.PostAsJsonAsync("/me/ticket", new { barcode }),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketAlreadyUsed
        );

        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync("/me/ticket", new { barcode = "REVOKED-1" }),
            HttpStatusCode.Conflict,
            ErrorCodes.UserAlreadyHasTicketLinked
        );
    }

    [Fact]
    public async Task ConcurrentClaimsAllowOnlyOneWinner()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (first, firstId) = await SignInAsync(app, "visitor");
        var (second, secondId) = await SignInAsync(app, "visitor");
        using var _1 = first;
        using var _2 = second;

        var barcode = "RACE-" + Guid.NewGuid().ToString("N")[..8];
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.Tickets.Add(new TicketEntity { Barcode = barcode, Role = "volunteer" });
            await db.SaveChangesAsync();
        }

        var responses = await Task.WhenAll(
            first.PostAsJsonAsync("/me/ticket", new { barcode }),
            second.PostAsJsonAsync("/me/ticket", new { barcode })
        );

        try
        {
            var winner = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
            var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            var problem = await loser.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(ErrorCodes.TicketAlreadyUsed, problem.GetProperty("code").GetString());
            var (winnerId, loserId) =
                winner == responses[0] ? (firstId, secondId) : (secondId, firstId);
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var ticket = await db.Tickets.AsNoTracking().SingleAsync(t => t.Barcode == barcode);
            Assert.Equal(winnerId, ticket.UsedByUserId);
            var losingUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == loserId);
            Assert.Equal("visitor", losingUser.Role);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }
}
