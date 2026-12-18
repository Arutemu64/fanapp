using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Schedule;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class ScheduleTests(AccountDatabaseFixture database)
    : IClassFixture<AccountDatabaseFixture>
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance() => _now = _now.AddMinutes(1);
    }

    private readonly Clock _clock = new();

    private WebApplicationFactory<Program> CreateApp(WebApplicationFactory<Program> root) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(_clock);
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

    private static async Task<HttpClient> SignInAsync(
        WebApplicationFactory<Program> app,
        string? permission = null
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "user" + token[..12] };
        if (permission != null)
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
        return client;
    }

    private static async Task ImportAsync(HttpClient client)
    {
        using var form = new MultipartFormDataContent();
        var bytes = await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "schedule-template.xlsx")
        );
        form.Add(new ByteArrayContent(bytes), "file", "schedule.xlsx");
        using var result = await client.PostAsync("/schedule/import", form);
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string path = "/schedule") =>
        await client.GetFromJsonAsync<JsonElement>(path);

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
    public async Task SchedulePermissionsAreSeparateAndOfflineWritesRequireMatchingIdentity()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        using var anonymous = app.CreateClient();
        using var visitor = await SignInAsync(app);
        using var setup = await SignInAsync(app, Permissions.ScheduleSetup);
        using var manager = await SignInAsync(app, Permissions.ScheduleManage);
        var id = Guid.NewGuid();
        (HttpMethod Method, string Path)[] management =
        [
            (HttpMethod.Get, "/schedule/changes"),
            (HttpMethod.Delete, $"/schedule/changes/{id}"),
            (HttpMethod.Put, "/schedule/current"),
            (HttpMethod.Delete, "/schedule/current"),
            (HttpMethod.Patch, $"/schedule/{id}"),
        ];
        (HttpMethod Method, string Path)[] settings =
        [
            (HttpMethod.Get, "/schedule/settings"),
            (HttpMethod.Patch, "/schedule/settings"),
            (HttpMethod.Post, "/schedule/import"),
        ];
        (HttpMethod Method, string Path)[] subscriptions =
        [
            (HttpMethod.Get, "/schedule/subscriptions"),
            (HttpMethod.Post, "/schedule/subscriptions"),
            (HttpMethod.Delete, $"/schedule/subscriptions/{id}"),
        ];
        foreach (var (method, path) in management.Concat(settings).Concat(subscriptions))
        {
            using var request = new HttpRequestMessage(method, path);
            await ExpectErrorAsync(
                await anonymous.SendAsync(request),
                HttpStatusCode.Unauthorized,
                "USER_NOT_AUTHENTICATED"
            );
        }

        foreach (var (method, path) in management.Concat(settings))
        {
            using var request = new HttpRequestMessage(method, path);
            var forbidden = management.Contains((method, path)) ? setup : manager;
            await ExpectErrorAsync(
                await forbidden.SendAsync(request),
                HttpStatusCode.Forbidden,
                "ACCESS_DENIED"
            );
        }

        visitor.DefaultRequestHeaders.Add("X-Expected-User-Id", id.ToString());
        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync(
                "/schedule/subscriptions",
                new { event_id = id, lead_minutes = 2 }
            ),
            HttpStatusCode.Forbidden,
            "ACCESS_DENIED"
        );
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await setup.PatchAsJsonAsync("/schedule/settings", new { changeover_seconds = 42 })
            ).StatusCode
        );
        Assert.Equal(
            42,
            (await GetAsync(anonymous, "/config"))
                .GetProperty("schedule_changeover_seconds")
                .GetInt32()
        );
        Assert.Equal(
            42,
            (await GetAsync(setup, "/schedule/settings"))
                .GetProperty("changeover_seconds")
                .GetInt32()
        );
        await ExpectErrorAsync(
            await setup.PatchAsJsonAsync(
                "/schedule/settings",
                new { announcement_cooldown_seconds = 0 }
            ),
            HttpStatusCode.UnprocessableEntity,
            "VALIDATION_ERROR"
        );
    }

    [Fact]
    public async Task StageChangesSerializeRetriesRevalidateAndUndoInRunningOrder()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        using var editor = await SignInAsync(app, Permissions.Wildcard);
        using var visitor = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db.ScheduleEntries.ExecuteDeleteAsync();
        await ImportAsync(editor);
        using var initial = await visitor.GetAsync("/schedule");
        var etag = initial.Headers.ETag!;
        Assert.True(initial.Headers.CacheControl!.NoCache);
        var entries = (await initial.Content.ReadFromJsonAsync<JsonElement>()).GetProperty(
            "entries"
        );
        Assert.Equal(9, entries.GetArrayLength());
        Assert.Equal("block_start", entries[1].GetProperty("type").GetString());
        Assert.False(entries[1].TryGetProperty("position", out _));
        Assert.False(entries[2].TryGetProperty("sort_order", out _));
        var block = entries[1].GetProperty("id").GetGuid();
        var first = entries[2].GetProperty("id").GetGuid();
        var second = entries[3].GetProperty("id").GetGuid();
        visitor.DefaultRequestHeaders.IfNoneMatch.Add(etag);
        Assert.Equal(HttpStatusCode.NotModified, (await visitor.GetAsync("/schedule")).StatusCode);

        await ExpectErrorAsync(
            await editor.PutAsJsonAsync("/schedule/current", new { event_id = block }),
            HttpStatusCode.NotFound,
            "EVENT_NOT_FOUND"
        );
        var requests = await Task.WhenAll(
            editor.PutAsJsonAsync("/schedule/current", new { event_id = first }),
            editor.PutAsJsonAsync("/schedule/current", new { event_id = first })
        );
        Assert.All(requests, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        using var changed = await visitor.GetAsync("/schedule");
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(etag, changed.Headers.ETag);
        var history = (await GetAsync(editor, "/schedule/changes")).GetProperty("schedule_changes");
        var current = Assert.Single(history.EnumerateArray());
        var firstChange = current.GetProperty("id").GetGuid();
        Assert.Equal("set_as_current", current.GetProperty("type").GetString());
        Assert.True(current.GetProperty("next_event_changed").GetBoolean());
        Assert.NotNull(current.GetProperty("user").GetProperty("username").GetString());
        var limited = await editor.DeleteAsync("/schedule/current");
        Assert.NotNull(limited.Headers.RetryAfter);
        await ExpectErrorAsync(limited, HttpStatusCode.TooManyRequests, "SCHEDULE_EDIT_TOO_FAST");

        _clock.Advance();
        await ExpectErrorAsync(
            await editor.PatchAsJsonAsync($"/schedule/{first}", new { is_skipped = true }),
            HttpStatusCode.BadRequest,
            "CURRENT_EVENT_NOT_ALLOWED"
        );
        await ExpectErrorAsync(
            await editor.PatchAsJsonAsync(
                $"/schedule/{second}",
                new { place_after_entry_id = second }
            ),
            HttpStatusCode.BadRequest,
            "SAME_EVENTS_ARE_NOT_ALLOWED"
        );
        await ExpectErrorAsync(
            await editor.PatchAsJsonAsync(
                $"/schedule/{second}",
                new { is_skipped = true, place_after_entry_id = first }
            ),
            HttpStatusCode.UnprocessableEntity,
            "VALIDATION_ERROR"
        );
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.PatchAsJsonAsync($"/schedule/{second}", new { is_skipped = true })
            ).StatusCode
        );
        Assert.Equal(
            JsonValueKind.Null,
            (await GetAsync(editor)).GetProperty("entries")[3].GetProperty("position").ValueKind
        );
        _clock.Advance();
        await ExpectErrorAsync(
            await editor.PutAsJsonAsync("/schedule/current", new { event_id = second }),
            HttpStatusCode.BadRequest,
            "SKIPPED_EVENT_NOT_ALLOWED"
        );

        var page = await GetAsync(editor, "/schedule/changes?limit=1");
        var skip = page.GetProperty("schedule_changes")[0];
        Assert.True(skip.GetProperty("next_event_changed").GetBoolean());
        var cursor = page.GetProperty("next_cursor").GetString();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.DeleteAsync($"/schedule/changes/{skip.GetProperty("id").GetGuid()}")
            ).StatusCode
        );
        var next = await GetAsync(editor, $"/schedule/changes?limit=1&cursor={cursor}");
        Assert.Equal(
            firstChange,
            next.GetProperty("schedule_changes")[0].GetProperty("id").GetGuid()
        );
        Assert.Equal(JsonValueKind.Null, next.GetProperty("next_cursor").ValueKind);
        await ExpectErrorAsync(
            await editor.GetAsync("/schedule/changes?cursor=bad"),
            HttpStatusCode.BadRequest,
            "INVALID_PAGE_CURSOR"
        );

        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.PatchAsJsonAsync(
                    $"/schedule/{first}",
                    new { place_after_entry_id = (Guid?)null }
                )
            ).StatusCode
        );
        Assert.Equal(
            first,
            (await GetAsync(editor)).GetProperty("entries")[0].GetProperty("id").GetGuid()
        );
        var moved = (await GetAsync(editor, "/schedule/changes")).GetProperty("schedule_changes")[
            0
        ];
        Assert.Equal(block, moved.GetProperty("related_entry").GetProperty("id").GetGuid());
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.DeleteAsync($"/schedule/changes/{moved.GetProperty("id").GetGuid()}")
            ).StatusCode
        );
        Assert.Equal(
            first,
            (await GetAsync(editor)).GetProperty("entries")[2].GetProperty("id").GetGuid()
        );
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await editor.PutAsJsonAsync("/schedule/current", new { event_id = second })).StatusCode
        );
        await ExpectErrorAsync(
            await editor.DeleteAsync($"/schedule/changes/{firstChange}"),
            HttpStatusCode.Conflict,
            "OUTDATED_SCHEDULE_CHANGE"
        );
        _clock.Advance();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await editor.DeleteAsync("/schedule/current")).StatusCode
        );
        Assert.Equal(
            JsonValueKind.Null,
            (await GetAsync(editor)).GetProperty("current_event_id").ValueKind
        );
        var clear = (await GetAsync(editor, "/schedule/changes")).GetProperty("schedule_changes")[
            0
        ];
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.DeleteAsync($"/schedule/changes/{clear.GetProperty("id").GetGuid()}")
            ).StatusCode
        );
        Assert.Equal(second, (await GetAsync(editor)).GetProperty("current_event_id").GetGuid());
    }

    [Fact]
    public async Task ImportPreservesNumberedSubscriptionsAndReplacesBreaks()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        using var setup = await SignInAsync(app, Permissions.ScheduleSetup);
        using var subscriber = await SignInAsync(app);
        using var other = await SignInAsync(app);
        await ImportAsync(setup);
        var before = (await GetAsync(other)).GetProperty("entries");
        var number = before[2].GetProperty("id").GetGuid();
        var opening = before[0].GetProperty("id").GetGuid();
        const string path = "/schedule/subscriptions";
        var body = new { event_id = number, lead_minutes = 15 };
        await ExpectErrorAsync(
            await subscriber.PostAsJsonAsync(path, new { event_id = number, lead_minutes = 241 }),
            HttpStatusCode.UnprocessableEntity,
            "VALIDATION_ERROR"
        );
        await ExpectErrorAsync(
            await subscriber.PostAsJsonAsync(
                path,
                new { event_id = before[1].GetProperty("id"), lead_minutes = 1 }
            ),
            HttpStatusCode.NotFound,
            "EVENT_NOT_FOUND"
        );
        using var result = await subscriber.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        var id = (await result.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("subscription_id")
            .GetGuid();
        Assert.Equal($"/api{path}/{id}", result.Headers.Location!.OriginalString);
        await ExpectErrorAsync(
            await subscriber.PostAsJsonAsync(path, body),
            HttpStatusCode.Conflict,
            "SUBSCRIPTION_ALREADY_EXISTS"
        );
        await ExpectErrorAsync(
            await other.DeleteAsync($"{path}/{id}"),
            HttpStatusCode.Forbidden,
            "ACCESS_DENIED"
        );
        Assert.Empty((await GetAsync(other, path)).GetProperty("subscriptions").EnumerateArray());
        Assert.Equal(
            HttpStatusCode.Created,
            (
                await subscriber.PostAsJsonAsync(path, new { event_id = opening, lead_minutes = 1 })
            ).StatusCode
        );
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "invalid.xlsx");
        using var rejected = await setup.PostAsync("/schedule/import", form);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("INVALID_SCHEDULE_FILE", problem.GetProperty("code").GetString());
        Assert.Equal("unreadable_file", problem.GetProperty("reason").GetString());
        Assert.True(JsonElement.DeepEquals(before, (await GetAsync(other)).GetProperty("entries")));

        await ImportAsync(setup);
        var after = (await GetAsync(other)).GetProperty("entries");
        Assert.NotEqual(opening, after[0].GetProperty("id").GetGuid());
        Assert.Equal(before[1].GetProperty("id").GetGuid(), after[1].GetProperty("id").GetGuid());
        var subscription = Assert.Single(
            (await GetAsync(subscriber, path)).GetProperty("subscriptions").EnumerateArray()
        );
        Assert.Equal(id, subscription.GetProperty("id").GetGuid());
        Assert.Equal(15, subscription.GetProperty("lead_minutes").GetInt32());
        Assert.Equal(2, subscription.GetProperty("event").GetProperty("position").GetInt32());
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await subscriber.DeleteAsync($"{path}/{id}")).StatusCode
        );
        await ExpectErrorAsync(
            await subscriber.DeleteAsync($"{path}/{id}"),
            HttpStatusCode.NotFound,
            "SUBSCRIPTION_NOT_FOUND"
        );
    }
}
