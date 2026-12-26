using System.Net;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class VotingTests
{
    [Fact]
    public async Task AddVoteWaitsForTicketLockAndRejectsAfterUnlink()
    {
        await using var app = await database.CreateAppAsync();

        var (_, _, participantId, _) = await SeedNominationAsync(app, isVotable: true, "lock");
        var (voter, voterId, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(app, withTicket: false, Permissions.VotingManage);
        using var _v = voter;
        using var _o = organizer;

        using var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                votingStartsAt = DateTimeOffset.UtcNow.AddMinutes(-5),
                votingEndsAt = DateTimeOffset.UtcNow.AddHours(1),
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, openResp.StatusCode);

        await using (var lockScope = app.Services.CreateAsyncScope())
        {
            var lockDb = lockScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            await using var tx = await lockDb.Database.BeginTransactionAsync();
            var ticket = await lockDb
                .Tickets.FromSql(
                    $"SELECT * FROM \"Tickets\" WHERE \"UsedByUserId\" = {voterId} FOR UPDATE"
                )
                .SingleAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var voteTask = voter.PostAsJsonAsync(
                "/voting/votes",
                new { participantId },
                timeout.Token
            );
            await PostgresLocks.WaitForBlockAsync(lockDb, voteTask, timeout.Token);

            ticket.UsedByUserId = null;
            await lockDb.Votes.Where(v => v.UserId == voterId).ExecuteDeleteAsync();
            await lockDb.SaveChangesAsync();
            await tx.CommitAsync();

            await ExpectErrorAsync(
                await voteTask,
                HttpStatusCode.Forbidden,
                ErrorCodes.VotingTicketRequired
            );
        }

        await using var verifyScope = app.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.Equal(0, await verifyDb.Votes.CountAsync(v => v.UserId == voterId));
    }

    [Fact]
    public async Task AddVoteAcquiresUserLockBeforeTicketToAvoidLinkDeadlock()
    {
        await using var app = await database.CreateAppAsync();

        var (_, _, participantId, _) = await SeedNominationAsync(app, isVotable: true, "linklock");
        var (voter, voterId, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(app, withTicket: false, Permissions.VotingManage);
        using var _v = voter;
        using var _o = organizer;

        using var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                votingStartsAt = DateTimeOffset.UtcNow.AddMinutes(-5),
                votingEndsAt = DateTimeOffset.UtcNow.AddHours(1),
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, openResp.StatusCode);

        await using var lockScope = app.Services.CreateAsyncScope();
        var lockDb = lockScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await using var tx = await lockDb.Database.BeginTransactionAsync();
        await lockDb.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM \"Users\" WHERE \"Id\" = {voterId} FOR UPDATE"
        );

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var voteTask = voter.PostAsJsonAsync("/voting/votes", new { participantId }, timeout.Token);
        await PostgresLocks.WaitForBlockAsync(lockDb, voteTask, timeout.Token);

        // Mirrors TicketService.LinkAsync: locks Tickets while still holding Users FOR UPDATE.
        await lockDb.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM \"Tickets\" WHERE \"UsedByUserId\" = {voterId} FOR UPDATE"
        );
        await tx.CommitAsync();

        using var voteResp = await voteTask;
        Assert.Equal(HttpStatusCode.Created, voteResp.StatusCode);
    }
}
