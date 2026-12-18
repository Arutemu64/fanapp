using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class VotingTests(AccountDatabaseFixture database)
    : IClassFixture<AccountDatabaseFixture>
{
    private WebApplicationFactory<Program> CreateApp(WebApplicationFactory<Program> root) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<DatabaseOptions>(options =>
                {
                    options.Host = database.Container.Hostname;
                    options.Port = database.Container.GetMappedPublicPort(5432);
                    options.User = "postgres";
                    options.Name = "postgres";
                    options.Password = "postgres";
                });
            })
        );

    private static async Task<(HttpClient Client, Guid UserId, string Username)> SignInAsync(
        WebApplicationFactory<Program> app,
        bool withTicket = false,
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        var username = "v" + token[..12];
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = username, Role = "visitor" };
        foreach (var permission in permissions)
        {
            user.Permissions.Add(new UserPermissionEntity { Permission = permission });
        }

        db.Users.Add(user);
        if (withTicket)
        {
            db.Tickets.Add(
                new TicketEntity
                {
                    Barcode = "V" + token[..11].ToUpperInvariant(),
                    Role = "visitor",
                    UsedByUserId = user.Id,
                }
            );
        }

        db.AuthSessions.Add(
            new AuthSessionEntity
            {
                UserId = user.Id,
                TokenHash = SessionService.HashToken(token),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
            }
        );
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Add("Cookie", $"session_id={token}");
        return (client, user.Id, username);
    }

    private static async Task ResetVotingStateAsync(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db.Votes.ExecuteDeleteAsync();
        await db.Participants.ExecuteDeleteAsync();
        await db.Nominations.ExecuteDeleteAsync();
        await db
            .AppSettings.Where(s => s.Id == AppSettingsEntity.SingletonId)
            .ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.VotingStartsAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.VotingEndsAt, (DateTimeOffset?)null)
            );
    }

    private static async Task<(
        Guid NominationId,
        string Code,
        Guid ParticipantA,
        Guid ParticipantB
    )> SeedNominationAsync(
        WebApplicationFactory<Program> app,
        bool isVotable,
        string? codePrefix = null
    )
    {
        var prefix = codePrefix ?? Guid.NewGuid().ToString("N")[..8];
        var cosplayBase = Random.Shared.Next(100_000, 900_000_000);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var nomination = new NominationEntity
        {
            Cosplay2Id = cosplayBase,
            Code = $"nom-{prefix}",
            Title = $"Номинация {prefix}",
            IsVotable = isVotable,
            WorksUrl = "https://example.com/works",
        };
        var pA = new ParticipantEntity
        {
            Cosplay2Id = cosplayBase + 1,
            Title = $"Участник А {prefix}",
            VotingNumber = 1,
            NominationId = nomination.Id,
        };
        var pB = new ParticipantEntity
        {
            Cosplay2Id = cosplayBase + 2,
            Title = $"Участник Б {prefix}",
            VotingNumber = 2,
            NominationId = nomination.Id,
        };
        db.Nominations.Add(nomination);
        db.Participants.AddRange(pA, pB);
        await db.SaveChangesAsync();
        return (nomination.Id, nomination.Code, pA.Id, pB.Id);
    }

    private static async Task ExpectErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code
    )
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(code, problem.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task StatusReflectsAuthenticationTicketAndWindow()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ResetVotingStateAsync(app);

        using var anonymous = app.CreateClient();
        var (noTicket, _, _) = await SignInAsync(app, withTicket: false);
        var (withTicket, _, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(app, withTicket: false, Permissions.VotingManage);
        using var _n = noTicket;
        using var _t = withTicket;
        using var _o = organizer;

        var anonStatus = await anonymous.GetFromJsonAsync<JsonElement>("/voting/status");
        Assert.False(anonStatus.GetProperty("can_vote").GetBoolean());
        Assert.Equal("not_authenticated", anonStatus.GetProperty("status").GetString());

        var noTicketStatus = await noTicket.GetFromJsonAsync<JsonElement>("/voting/status");
        Assert.False(noTicketStatus.GetProperty("can_vote").GetBoolean());
        Assert.Equal("no_ticket", noTicketStatus.GetProperty("status").GetString());

        var closedStatus = await withTicket.GetFromJsonAsync<JsonElement>("/voting/status");
        Assert.False(closedStatus.GetProperty("can_vote").GetBoolean());
        Assert.Equal("disabled", closedStatus.GetProperty("status").GetString());

        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        var end = DateTimeOffset.UtcNow.AddHours(1);
        using var rangeResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new { voting_starts_at = start, voting_ends_at = end }
        );
        Assert.Equal(HttpStatusCode.NoContent, rangeResp.StatusCode);

        var openStatus = await withTicket.GetFromJsonAsync<JsonElement>("/voting/status");
        Assert.True(openStatus.GetProperty("can_vote").GetBoolean());
        Assert.Equal("open", openStatus.GetProperty("status").GetString());
    }

    [Fact]
    public async Task VoteLifecycleGuardsConcurrencyAndUnlinkCleanup()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ResetVotingStateAsync(app);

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
            await anonymous.PostAsJsonAsync("/voting/votes", new { participant_id = pA }),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );
        await ExpectErrorAsync(
            await noTicket.PostAsJsonAsync("/voting/votes", new { participant_id = pA }),
            HttpStatusCode.Forbidden,
            ErrorCodes.VotingTicketRequired
        );
        await ExpectErrorAsync(
            await voter.PostAsJsonAsync("/voting/votes", new { participant_id = pA }),
            HttpStatusCode.Forbidden,
            ErrorCodes.VotingDisabled
        );

        // Open voting window.
        var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                voting_starts_at = DateTimeOffset.UtcNow.AddMinutes(-5),
                voting_ends_at = DateTimeOffset.UtcNow.AddHours(1),
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, openResp.StatusCode);

        await ExpectErrorAsync(
            await voter.PostAsJsonAsync("/voting/votes", new { participant_id = closedP }),
            HttpStatusCode.Forbidden,
            ErrorCodes.NominationNotVotable
        );
        await ExpectErrorAsync(
            await voter.PostAsJsonAsync(
                "/voting/votes",
                new { participant_id = Guid.CreateVersion7() }
            ),
            HttpStatusCode.NotFound,
            ErrorCodes.ParticipantNotFound
        );

        // Concurrent votes in the same nomination: exactly one succeeds, the other gets 409.
        var raceResponses = await Task.WhenAll(
            voter.PostAsJsonAsync("/voting/votes", new { participant_id = pA }),
            voter.PostAsJsonAsync("/voting/votes", new { participant_id = pB })
        );
        var created = raceResponses.Single(r => r.StatusCode == HttpStatusCode.Created);
        var conflict = raceResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        await ExpectErrorAsync(
            conflict,
            HttpStatusCode.Conflict,
            ErrorCodes.AlreadyVotedInThisNomination
        );

        var voteId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("vote_id")
            .GetGuid();
        Assert.Equal($"/voting/votes/{voteId}", created.Headers.Location?.ToString());
        created.Dispose();

        // Nomination details reflect vote count and current user's vote.
        var details = await voter.GetFromJsonAsync<JsonElement>($"/voting/nominations/{openCode}");
        Assert.Equal(openNomId, details.GetProperty("id").GetGuid());
        Assert.Equal(voteId, details.GetProperty("user_vote").GetProperty("id").GetGuid());
        Assert.Equal(
            1,
            details
                .GetProperty("participants")
                .EnumerateArray()
                .Sum(p => p.GetProperty("votes_count").GetInt32())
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
            new { participant_id = pA }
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

    [Fact]
    public async Task OrganizerControlsDashboardTimeRangeAndContestDraw()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ResetVotingStateAsync(app);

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
                new { is_votable = false }
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );

        // Validation rules on time range and empty nomination patch.
        await ExpectErrorAsync(
            await organizer.PutAsJsonAsync(
                "/voting/time-range",
                new
                {
                    voting_starts_at = DateTimeOffset.UtcNow,
                    voting_ends_at = (DateTimeOffset?)null,
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.InvalidVotingTimeRange
        );
        await ExpectErrorAsync(
            await organizer.PutAsJsonAsync(
                "/voting/time-range",
                new
                {
                    voting_starts_at = DateTimeOffset.UtcNow.AddHours(2),
                    voting_ends_at = DateTimeOffset.UtcNow.AddHours(1),
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.InvalidVotingTimeRange
        );
        using var naiveContent = new StringContent(
            """{"voting_starts_at":"2026-12-20T12:00:00","voting_ends_at":"2026-12-20T18:00:00"}""",
            Encoding.UTF8,
            "application/json"
        );
        await ExpectErrorAsync(
            await organizer.PutAsync("/voting/time-range", naiveContent),
            HttpStatusCode.UnprocessableEntity,
            ErrorCodes.ValidationError
        );
        await ExpectErrorAsync(
            await organizer.PatchAsJsonAsync($"/voting/nominations/{nomA}", new { }),
            HttpStatusCode.UnprocessableEntity,
            ErrorCodes.ValidationError
        );

        using var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                voting_starts_at = DateTimeOffset.UtcNow.AddMinutes(-5),
                voting_ends_at = DateTimeOffset.UtcNow.AddHours(1),
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, openResp.StatusCode);

        // Empty draw pool before any full voter.
        var emptyDraw = await organizer.PostAsync("/voting/contest/draw", null);
        Assert.Equal(HttpStatusCode.OK, emptyDraw.StatusCode);
        var emptyBody = await emptyDraw.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, emptyBody.GetProperty("winner").ValueKind);
        Assert.Equal(0, emptyBody.GetProperty("pool_size").GetInt32());

        // Tie in nomA between a1 (voting_number 1) and a2 (voting_number 2) -> a1 leads.
        Assert.Equal(
            HttpStatusCode.Created,
            (
                await fullVoter.PostAsJsonAsync("/voting/votes", new { participant_id = a2 })
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Created,
            (
                await fullVoter.PostAsJsonAsync("/voting/votes", new { participant_id = b1 })
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Created,
            (
                await partialVoter.PostAsJsonAsync("/voting/votes", new { participant_id = a1 })
            ).StatusCode
        );

        var dashboard = await organizer.GetFromJsonAsync<JsonElement>("/voting/dashboard");
        Assert.Equal(1, dashboard.GetProperty("contest_pool_size").GetInt32());
        var nomADash = dashboard
            .GetProperty("nominations")
            .EnumerateArray()
            .Single(n => n.GetProperty("id").GetGuid() == nomA);
        Assert.Equal(2, nomADash.GetProperty("total_votes").GetInt32());
        Assert.Equal(a1, nomADash.GetProperty("leader").GetProperty("participant_id").GetGuid());

        var draw = await organizer.PostAsync("/voting/contest/draw", null);
        Assert.Equal(HttpStatusCode.OK, draw.StatusCode);
        var drawBody = await draw.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, drawBody.GetProperty("pool_size").GetInt32());
        Assert.Equal(fullVoterId, drawBody.GetProperty("winner").GetProperty("id").GetGuid());

        // Taking nomB out of voting keeps existing votes and drops nomB requirement.
        using var patchResp = await organizer.PatchAsJsonAsync(
            $"/voting/nominations/{nomB}",
            new { is_votable = false }
        );
        Assert.Equal(HttpStatusCode.NoContent, patchResp.StatusCode);
        var afterPatchDash = await organizer.GetFromJsonAsync<JsonElement>("/voting/dashboard");
        Assert.Equal(2, afterPatchDash.GetProperty("contest_pool_size").GetInt32());
        var nomBDash = afterPatchDash
            .GetProperty("nominations")
            .EnumerateArray()
            .Single(n => n.GetProperty("id").GetGuid() == nomB);
        Assert.False(nomBDash.GetProperty("is_votable").GetBoolean());
        Assert.Equal(1, nomBDash.GetProperty("total_votes").GetInt32());
    }

    [Fact]
    public async Task AddVoteWaitsForTicketLockAndRejectsAfterUnlink()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ResetVotingStateAsync(app);

        var (_, _, participantId, _) = await SeedNominationAsync(app, isVotable: true, "lock");
        var (voter, voterId, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(app, withTicket: false, Permissions.VotingManage);
        using var _v = voter;
        using var _o = organizer;

        using var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                voting_starts_at = DateTimeOffset.UtcNow.AddMinutes(-5),
                voting_ends_at = DateTimeOffset.UtcNow.AddHours(1),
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

            var voteTask = voter.PostAsJsonAsync(
                "/voting/votes",
                new { participant_id = participantId }
            );
            await Task.Delay(300);
            Assert.False(voteTask.IsCompleted);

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
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ResetVotingStateAsync(app);

        var (_, _, participantId, _) = await SeedNominationAsync(app, isVotable: true, "linklock");
        var (voter, voterId, _) = await SignInAsync(app, withTicket: true);
        var (organizer, _, _) = await SignInAsync(app, withTicket: false, Permissions.VotingManage);
        using var _v = voter;
        using var _o = organizer;

        using var openResp = await organizer.PutAsJsonAsync(
            "/voting/time-range",
            new
            {
                voting_starts_at = DateTimeOffset.UtcNow.AddMinutes(-5),
                voting_ends_at = DateTimeOffset.UtcNow.AddHours(1),
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, openResp.StatusCode);

        await using var lockScope = app.Services.CreateAsyncScope();
        var lockDb = lockScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await using var tx = await lockDb.Database.BeginTransactionAsync();
        await lockDb.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM \"Users\" WHERE \"Id\" = {voterId} FOR UPDATE"
        );

        var voteTask = voter.PostAsJsonAsync(
            "/voting/votes",
            new { participant_id = participantId }
        );
        await Task.Delay(250);
        Assert.False(voteTask.IsCompleted);

        // Mirrors TicketService.LinkAsync: locks Tickets while still holding Users FOR UPDATE.
        await lockDb.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM \"Tickets\" WHERE \"UsedByUserId\" = {voterId} FOR UPDATE"
        );
        await tx.CommitAsync();

        using var voteResp = await voteTask;
        Assert.Equal(HttpStatusCode.Created, voteResp.StatusCode);
    }
}
