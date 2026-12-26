using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class VotingTests
{
    [Fact]
    public async Task StatusReflectsAuthenticationTicketAndWindow()
    {
        await using var root = await database.CreateAppAsync();
        var clock = new ManualTimeProvider(
            DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        );
        await using var app = root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock))
        );

        using var anonymous = app.CreateClient();
        var (noTicket, _, _) = await SignInAsync(app, withTicket: false);
        var (withTicket, _, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(app, withTicket: false, Permissions.VotingManage);
        using var _n = noTicket;
        using var _t = withTicket;
        using var _o = organizer;

        var anonStatus = await anonymous.GetFromJsonAsync<JsonElement>("/voting/status");
        Assert.False(anonStatus.GetProperty("canVote").GetBoolean());
        Assert.Equal("not_authenticated", anonStatus.GetProperty("status").GetString());

        var noTicketStatus = await noTicket.GetFromJsonAsync<JsonElement>("/voting/status");
        Assert.False(noTicketStatus.GetProperty("canVote").GetBoolean());
        Assert.Equal("no_ticket", noTicketStatus.GetProperty("status").GetString());

        var closedStatus = await withTicket.GetFromJsonAsync<JsonElement>("/voting/status");
        Assert.False(closedStatus.GetProperty("canVote").GetBoolean());
        Assert.Equal("disabled", closedStatus.GetProperty("status").GetString());

        var start = clock.GetUtcNow().AddSeconds(1);
        var end = start.AddMinutes(1);
        using var rangeResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new { votingStartsAt = start, votingEndsAt = end }
        );
        Assert.Equal(HttpStatusCode.NoContent, rangeResp.StatusCode);

        await AssertWindowAsync(false);
        clock.Advance(TimeSpan.FromSeconds(1));
        await AssertWindowAsync(true);
        clock.Advance(TimeSpan.FromSeconds(59));
        await AssertWindowAsync(true);
        clock.Advance(TimeSpan.FromSeconds(1));
        await AssertWindowAsync(false);

        async Task AssertWindowAsync(bool open)
        {
            var status = await withTicket.GetFromJsonAsync<JsonElement>("/voting/status");
            Assert.Equal(open, status.GetProperty("canVote").GetBoolean());
            Assert.Equal(open ? "open" : "disabled", status.GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task VoteLifecycleGuardsConcurrencyAndUnlinkCleanup()
    {
        await using var app = await database.CreateAppAsync();

        var (openNomId, openCode, pA, pB) = await SeedNominationAsync(
            app,
            isVotable: true,
            "alpha"
        );
        var (closedNomId, closedCode, closedP, _) = await SeedNominationAsync(
            app,
            isVotable: false,
            "beta"
        );

        using var anonymous = app.CreateClient();
        var (noTicket, _, _) = await SignInAsync(app, withTicket: false);
        var (voter, voterId, _) = await SignInAsync(app, withTicket: true);
        var (otherVoter, _, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(
            app,
            withTicket: false,
            Permissions.VotingManage,
            Permissions.UsersManage
        );
        using var _n = noTicket;
        using var _v = voter;
        using var _ov = otherVoter;
        using var _o = organizer;

        // Public browsing shows only votable nominations.
        var list = await anonymous.GetFromJsonAsync<JsonElement>("/voting/nominations");
        Assert.Single(list.GetProperty("nominations").EnumerateArray());
        Assert.Equal(openCode, list.GetProperty("nominations")[0].GetProperty("code").GetString());
        await ExpectErrorAsync(
            await anonymous.GetAsync($"/voting/nominations/{closedCode}"),
            HttpStatusCode.NotFound,
            ErrorCodes.NominationNotFound
        );

        // Closed window & missing ticket rejections.
        await ExpectErrorAsync(
            await anonymous.PostAsJsonAsync("/voting/votes", new { participantId = pA }),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );
        await ExpectErrorAsync(
            await noTicket.PostAsJsonAsync("/voting/votes", new { participantId = pA }),
            HttpStatusCode.Forbidden,
            ErrorCodes.VotingTicketRequired
        );
        await ExpectErrorAsync(
            await voter.PostAsJsonAsync("/voting/votes", new { participantId = pA }),
            HttpStatusCode.Forbidden,
            ErrorCodes.VotingDisabled
        );

        // Open voting window.
        var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                votingStartsAt = DateTimeOffset.UtcNow.AddMinutes(-5),
                votingEndsAt = DateTimeOffset.UtcNow.AddHours(1),
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, openResp.StatusCode);

        await ExpectErrorAsync(
            await voter.PostAsJsonAsync("/voting/votes", new { participantId = closedP }),
            HttpStatusCode.Forbidden,
            ErrorCodes.NominationNotVotable
        );
        await ExpectErrorAsync(
            await voter.PostAsJsonAsync(
                "/voting/votes",
                new { participantId = Guid.CreateVersion7() }
            ),
            HttpStatusCode.NotFound,
            ErrorCodes.ParticipantNotFound
        );

        // Concurrent votes in the same nomination: exactly one succeeds, the other gets 409.
        var raceResponses = await Task.WhenAll(
            voter.PostAsJsonAsync("/voting/votes", new { participantId = pA }),
            voter.PostAsJsonAsync("/voting/votes", new { participantId = pB })
        );
        var created = raceResponses.Single(r => r.StatusCode == HttpStatusCode.Created);
        var conflict = raceResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        await ExpectErrorAsync(
            conflict,
            HttpStatusCode.Conflict,
            ErrorCodes.AlreadyVotedInThisNomination
        );

        var voteId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("voteId")
            .GetGuid();
        Assert.Equal($"/voting/votes/{voteId}", created.Headers.Location?.ToString());
        created.Dispose();

        // Nomination details reflect vote count and current user's vote.
        var details = await voter.GetFromJsonAsync<JsonElement>($"/voting/nominations/{openCode}");
        Assert.Equal(openNomId, details.GetProperty("id").GetGuid());
        Assert.Equal(voteId, details.GetProperty("userVote").GetProperty("id").GetGuid());
        Assert.Equal(
            1,
            details
                .GetProperty("participants")
                .EnumerateArray()
                .Sum(p => p.GetProperty("votesCount").GetInt32())
        );

        // Another user cannot cancel someone else's vote.
        await ExpectErrorAsync(
            await otherVoter.DeleteAsync($"/voting/votes/{voteId}"),
            HttpStatusCode.NotFound,
            ErrorCodes.VoteNotFound
        );

        // Cancel own vote succeeds, repeating fails with 404.
        using var cancelResp = await voter.DeleteAsync($"/voting/votes/{voteId}");
        Assert.Equal(HttpStatusCode.NoContent, cancelResp.StatusCode);
        await ExpectErrorAsync(
            await voter.DeleteAsync($"/voting/votes/{voteId}"),
            HttpStatusCode.NotFound,
            ErrorCodes.VoteNotFound
        );

        // Re-vote then unlink user ticket: deletes the user's votes atomically.
        using var revoteResp = await voter.PostAsJsonAsync(
            "/voting/votes",
            new { participantId = pA }
        );
        Assert.Equal(HttpStatusCode.Created, revoteResp.StatusCode);
        using var unlinkResp = await organizer.DeleteAsync($"/users/{voterId}/ticket");
        Assert.Equal(HttpStatusCode.NoContent, unlinkResp.StatusCode);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            Assert.Equal(0, await db.Votes.CountAsync(v => v.UserId == voterId));
        }

        // Non-votable nomination remains visible on organizer dashboard.
        var dash = await organizer.GetFromJsonAsync<JsonElement>("/voting/dashboard");
        Assert.Contains(dash.GetProperty("nominations").EnumerateArray(), n =>
            n.GetProperty("id").GetGuid() == closedNomId
        );
    }
}
