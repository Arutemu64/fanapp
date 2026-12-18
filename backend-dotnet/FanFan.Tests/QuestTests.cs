using System.Net;
using System.Net.Http.Json;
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

public sealed class QuestTests(AccountDatabaseFixture database)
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

    private static async Task<(
        HttpClient Client,
        Guid UserId,
        int Number,
        string Username
    )> SignInAsync(
        WebApplicationFactory<Program> app,
        string? usernamePrefix = null,
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        var username = (usernamePrefix ?? "q") + token[..10];
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = username, Role = "visitor" };
        foreach (var permission in permissions)
        {
            user.Permissions.Add(new UserPermissionEntity { Permission = permission });
        }

        db.Users.Add(user);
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
        return (client, user.Id, user.Number, username);
    }

    private static async Task ConfigureQuestAsync(
        WebApplicationFactory<Program> app,
        bool enabled,
        int maxAward = 100,
        int cancelWindowMinutes = 15
    )
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db.QuestAwards.ExecuteDeleteAsync();
        await db
            .AppSettings.Where(s => s.Id == AppSettingsEntity.SingletonId)
            .ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.QuestEnabled, enabled)
                    .SetProperty(x => x.QuestMaxAward, maxAward)
                    .SetProperty(x => x.QuestCancelWindowMinutes, cancelWindowMinutes)
            );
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
    public async Task DisabledQuestAndPermissionsAreEnforced()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ConfigureQuestAsync(app, enabled: false);

        using var anonymous = app.CreateClient();
        var (visitor, _, number, _) = await SignInAsync(app);
        var (volunteer, _, _, _) = await SignInAsync(app, null, Permissions.QuestAward);
        using var _vis = visitor;
        using var _vol = volunteer;

        await ExpectErrorAsync(
            await anonymous.GetAsync("/quest"),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );
        await ExpectErrorAsync(
            await visitor.GetAsync("/quest"),
            HttpStatusCode.Forbidden,
            ErrorCodes.QuestDisabled
        );
        await ExpectErrorAsync(
            await visitor.GetAsync("/quest/history"),
            HttpStatusCode.Forbidden,
            ErrorCodes.QuestDisabled
        );
        await ExpectErrorAsync(
            await visitor.GetAsync($"/quest/players/{number}"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await volunteer.GetAsync($"/quest/players/{number}"),
            HttpStatusCode.Forbidden,
            ErrorCodes.QuestDisabled
        );
        await ExpectErrorAsync(
            await visitor.GetAsync("/quest/awards"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
    }

    [Fact]
    public async Task AwardReplayValidationAndCancelWindowWorkEndToEnd()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ConfigureQuestAsync(app, enabled: true, maxAward: 50, cancelWindowMinutes: 15);

        var (player, playerId, playerNumber, playerUsername) = await SignInAsync(app, "Hero_");
        var (volunteer, _, volunteerNumber, _) = await SignInAsync(
            app,
            "Vol_",
            Permissions.QuestAward
        );
        var (otherVolunteer, _, _, _) = await SignInAsync(app, "VolB_", Permissions.QuestAward);
        var (manager, _, _, _) = await SignInAsync(app, "Mgr_", Permissions.QuestManage);
        using var _p = player;
        using var _v = volunteer;
        using var _ov = otherVolunteer;
        using var _m = manager;

        // Player lookup escapes LIKE metacharacters and matches exact user number.
        var byPrefix = await volunteer.GetFromJsonAsync<JsonElement>(
            $"/quest/players?q={Uri.EscapeDataString("hero_")}"
        );
        Assert.Contains(byPrefix.GetProperty("players").EnumerateArray(), p =>
            p.GetProperty("id").GetGuid() == playerId
        );
        var byWildcard = await volunteer.GetFromJsonAsync<JsonElement>(
            $"/quest/players?q={Uri.EscapeDataString("hero%")}"
        );
        Assert.Empty(byWildcard.GetProperty("players").EnumerateArray());
        var byNumber = await volunteer.GetFromJsonAsync<JsonElement>(
            $"/quest/players?q={playerNumber}"
        );
        Assert.Equal(playerId, byNumber.GetProperty("players")[0].GetProperty("id").GetGuid());
        await ExpectErrorAsync(
            await volunteer.GetAsync("/quest/players/99"),
            HttpStatusCode.UnprocessableEntity,
            ErrorCodes.ValidationError
        );

        // Validation guards.
        await ExpectErrorAsync(
            await volunteer.PostAsJsonAsync(
                "/quest/awards",
                new
                {
                    award_id = Guid.NewGuid(),
                    user_number = playerNumber,
                    amount = 10,
                    message = "ok",
                }
            ),
            HttpStatusCode.UnprocessableEntity,
            ErrorCodes.ValidationError
        );
        await ExpectErrorAsync(
            await volunteer.PostAsJsonAsync(
                "/quest/awards",
                new
                {
                    award_id = Guid.CreateVersion7(),
                    user_number = volunteerNumber,
                    amount = 10,
                    message = "self",
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.CannotAwardSelf
        );
        await ExpectErrorAsync(
            await volunteer.PostAsJsonAsync(
                "/quest/awards",
                new
                {
                    award_id = Guid.CreateVersion7(),
                    user_number = playerNumber,
                    amount = 51,
                    message = "big",
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.QuestAwardAmountOutOfRange
        );

        // Concurrent identical UUIDv7 replay succeeds idempotently; mismatch returns 409.
        var awardId = Guid.CreateVersion7();
        var payload = new
        {
            award_id = awardId,
            user_number = playerNumber,
            amount = 25,
            message = "  За фото  ",
        };
        var race = await Task.WhenAll(
            volunteer.PostAsJsonAsync("/quest/awards", payload),
            volunteer.PostAsJsonAsync("/quest/awards", payload)
        );
        foreach (var resp in race)
        {
            using (resp)
            {
                Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
                Assert.Equal(
                    awardId,
                    (await resp.Content.ReadFromJsonAsync<JsonElement>())
                        .GetProperty("award_id")
                        .GetGuid()
                );
            }
        }

        await ExpectErrorAsync(
            await volunteer.PostAsJsonAsync(
                "/quest/awards",
                new
                {
                    award_id = awardId,
                    user_number = playerNumber,
                    amount = 30,
                    message = "other",
                }
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.QuestAwardAlreadyExists
        );

        // Player balance and history reflect the single award.
        var quest = await player.GetFromJsonAsync<JsonElement>("/quest");
        Assert.Equal(25, quest.GetProperty("points").GetInt32());
        Assert.Equal(1, quest.GetProperty("rank").GetInt32());
        Assert.Equal(JsonValueKind.Null, quest.GetProperty("own_entry").ValueKind);

        var playerView = await volunteer.GetFromJsonAsync<JsonElement>(
            $"/quest/players/{playerNumber}"
        );
        Assert.Equal(playerUsername, playerView.GetProperty("username").GetString());
        Assert.Equal(25, playerView.GetProperty("points").GetInt32());

        // Another volunteer cannot see or cancel someone else's award.
        var otherList = await otherVolunteer.GetFromJsonAsync<JsonElement>("/quest/awards");
        Assert.Empty(otherList.GetProperty("awards").EnumerateArray());
        await ExpectErrorAsync(
            await otherVolunteer.PostAsync($"/quest/awards/{awardId}/cancel", null),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );

        // Expire cancel window: volunteer is blocked, manager still succeeds.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            await db
                .QuestAwards.Where(a => a.Id == awardId)
                .ExecuteUpdateAsync(a =>
                    a.SetProperty(x => x.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-20))
                );
        }

        var volAwards = await volunteer.GetFromJsonAsync<JsonElement>("/quest/awards");
        Assert.False(volAwards.GetProperty("awards")[0].GetProperty("can_cancel").GetBoolean());
        await ExpectErrorAsync(
            await volunteer.PostAsync($"/quest/awards/{awardId}/cancel", null),
            HttpStatusCode.Conflict,
            ErrorCodes.QuestAwardCancelWindowExpired
        );

        var mgrAwards = await manager.GetFromJsonAsync<JsonElement>("/quest/awards");
        Assert.True(mgrAwards.GetProperty("awards")[0].GetProperty("can_cancel").GetBoolean());
        using var cancelResp = await manager.PostAsync($"/quest/awards/{awardId}/cancel", null);
        Assert.Equal(HttpStatusCode.NoContent, cancelResp.StatusCode);
        await ExpectErrorAsync(
            await manager.PostAsync($"/quest/awards/{awardId}/cancel", null),
            HttpStatusCode.Conflict,
            ErrorCodes.QuestAwardAlreadyCancelled
        );

        // History keeps cancelled awards while balance drops to zero.
        var history = await player.GetFromJsonAsync<JsonElement>("/quest/history?limit=10");
        Assert.Single(history.GetProperty("awards").EnumerateArray());
        Assert.NotEqual(
            JsonValueKind.Null,
            history.GetProperty("awards")[0].GetProperty("cancelled_at").ValueKind
        );
        var questAfter = await player.GetFromJsonAsync<JsonElement>("/quest");
        Assert.Equal(0, questAfter.GetProperty("points").GetInt32());
        Assert.Equal(JsonValueKind.Null, questAfter.GetProperty("rank").ValueKind);
    }

    [Fact]
    public async Task LeaderboardTieBreaksByEarlierTimestampAndShowsOwnEntryBeyondTopTen()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        await ConfigureQuestAsync(app, enabled: true, maxAward: 100);

        var users = new List<(Guid Id, DateTimeOffset At)>();
        var baseTime = DateTimeOffset.UtcNow.AddHours(-2);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            for (var i = 0; i < 11; i++)
            {
                var u = new UserEntity
                {
                    Username = $"lb_{i}_{Guid.NewGuid():N}"[..16],
                    Role = "visitor",
                };
                db.Users.Add(u);
                var at = baseTime.AddMinutes(i);
                db.QuestAwards.Add(
                    new QuestAwardEntity
                    {
                        UserId = u.Id,
                        Amount = 10,
                        Message = "tie",
                        CreatedAt = at,
                    }
                );
                users.Add((u.Id, at));
            }

            await db.SaveChangesAsync();
        }

        // Sign in as the 11th player (last to reach 10 points).
        var eleventhId = users[^1].Id;
        var token = Guid.NewGuid().ToString("N");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.AuthSessions.Add(
                new AuthSessionEntity
                {
                    UserId = eleventhId,
                    TokenHash = SessionService.HashToken(token),
                    ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                }
            );
            await db.SaveChangesAsync();
        }

        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", $"session_id={token}");
        var quest = await client.GetFromJsonAsync<JsonElement>("/quest");
        Assert.Equal(10, quest.GetProperty("leaderboard_entries").GetArrayLength());
        Assert.Equal(
            users[0].Id,
            quest
                .GetProperty("leaderboard_entries")[0]
                .GetProperty("player")
                .GetProperty("id")
                .GetGuid()
        );
        Assert.Equal(11, quest.GetProperty("rank").GetInt32());
        Assert.Equal(11, quest.GetProperty("own_entry").GetProperty("rank").GetInt32());
        Assert.Equal(
            eleventhId,
            quest.GetProperty("own_entry").GetProperty("player").GetProperty("id").GetGuid()
        );
    }
}
