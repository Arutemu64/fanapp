using System.Net;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using Xunit;

namespace FanFan.Tests;

public sealed partial class VotingTests
{
    [Fact]
    public async Task OrganizerControlsDashboardTimeRangeAndContestDraw()
    {
        await using var app = await database.CreateAppAsync();

        var (nomA, _, a1, a2) = await SeedNominationAsync(app, isVotable: true, "one");
        var (nomB, _, b1, _) = await SeedNominationAsync(app, isVotable: true, "two");

        var (visitor, _, _) = await SignInAsync(app, withTicket: true);
        var (fullVoter, fullVoterId, _) = await SignInAsync(app, withTicket: true);
        var (partialVoter, _, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(app, withTicket: false, Permissions.VotingManage);
        using var _vis = visitor;
        using var _fv = fullVoter;
        using var _pv = partialVoter;
        using var _o = organizer;

        // Access control.
        await ExpectErrorAsync(
            await visitor.GetAsync("/voting/dashboard"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.PostAsync("/voting/contest/draw", null),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.PatchAsJsonAsync(
                $"/voting/nominations/{nomA}",
                new { isVotable = false }
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );

        // Validation rules on time range and empty nomination patch.
        await ExpectErrorAsync(
            await organizer.PutAsJsonAsync(
                "/voting/time-range",
                new { votingStartsAt = DateTimeOffset.UtcNow, votingEndsAt = (DateTimeOffset?)null }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.InvalidVotingTimeRange
        );
        await ExpectErrorAsync(
            await organizer.PutAsJsonAsync(
                "/voting/time-range",
                new
                {
                    votingStartsAt = DateTimeOffset.UtcNow.AddHours(2),
                    votingEndsAt = DateTimeOffset.UtcNow.AddHours(1),
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.InvalidVotingTimeRange
        );
        using var naiveContent = new StringContent(
            """{"votingStartsAt":"2026-12-20T12:00:00","votingEndsAt":"2026-12-20T18:00:00"}""",
            Encoding.UTF8,
            "application/json"
        );
        await ExpectErrorAsync(
            await organizer.PutAsync("/voting/time-range", naiveContent),
            HttpStatusCode.BadRequest,
            ErrorCodes.ValidationError
        );
        await ExpectErrorAsync(
            await organizer.PatchAsJsonAsync($"/voting/nominations/{nomA}", new { }),
            HttpStatusCode.BadRequest,
            ErrorCodes.ValidationError
        );

        using var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                votingStartsAt = DateTimeOffset.UtcNow.AddMinutes(-5),
                votingEndsAt = DateTimeOffset.UtcNow.AddHours(1),
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, openResp.StatusCode);

        // Empty draw pool before any full voter.
        var emptyDraw = await organizer.PostAsync("/voting/contest/draw", null);
        Assert.Equal(HttpStatusCode.OK, emptyDraw.StatusCode);
        var emptyBody = await emptyDraw.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, emptyBody.GetProperty("winner").ValueKind);
        Assert.Equal(0, emptyBody.GetProperty("poolSize").GetInt32());

        // Tie in nomA between a1 (votingNumber 1) and a2 (votingNumber 2) -> a1 leads.
        Assert.Equal(
            HttpStatusCode.Created,
            (
                await fullVoter.PostAsJsonAsync("/voting/votes", new { participantId = a2 })
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Created,
            (
                await fullVoter.PostAsJsonAsync("/voting/votes", new { participantId = b1 })
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Created,
            (
                await partialVoter.PostAsJsonAsync("/voting/votes", new { participantId = a1 })
            ).StatusCode
        );

        var dashboard = await organizer.GetFromJsonAsync<JsonElement>("/voting/dashboard");
        Assert.Equal(1, dashboard.GetProperty("contestPoolSize").GetInt32());
        var nomADash = dashboard
            .GetProperty("nominations")
            .EnumerateArray()
            .Single(n => n.GetProperty("id").GetGuid() == nomA);
        Assert.Equal(2, nomADash.GetProperty("totalVotes").GetInt32());
        Assert.Equal(a1, nomADash.GetProperty("leader").GetProperty("participantId").GetGuid());

        var draw = await organizer.PostAsync("/voting/contest/draw", null);
        Assert.Equal(HttpStatusCode.OK, draw.StatusCode);
        var drawBody = await draw.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, drawBody.GetProperty("poolSize").GetInt32());
        Assert.Equal(fullVoterId, drawBody.GetProperty("winner").GetProperty("id").GetGuid());

        // Taking nomB out of voting keeps existing votes and drops nomB requirement.
        using var patchResp = await organizer.PatchAsJsonAsync(
            $"/voting/nominations/{nomB}",
            new { isVotable = false }
        );
        Assert.Equal(HttpStatusCode.NoContent, patchResp.StatusCode);
        var afterPatchDash = await organizer.GetFromJsonAsync<JsonElement>("/voting/dashboard");
        Assert.Equal(2, afterPatchDash.GetProperty("contestPoolSize").GetInt32());
        var nomBDash = afterPatchDash
            .GetProperty("nominations")
            .EnumerateArray()
            .Single(n => n.GetProperty("id").GetGuid() == nomB);
        Assert.False(nomBDash.GetProperty("isVotable").GetBoolean());
        Assert.Equal(1, nomBDash.GetProperty("totalVotes").GetInt32());
    }
}
