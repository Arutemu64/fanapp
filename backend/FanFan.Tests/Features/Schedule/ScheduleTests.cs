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
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class ScheduleTests(PostgresFixture database)
{
    private readonly ManualTimeProvider _clock = new(DateTimeOffset.UtcNow);

    private WebApplicationFactory<Program> CreateApp(WebApplicationFactory<Program> root) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(_clock);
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
        await TestUser.SignInAsync(db, client, user, token);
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
    public async Task ScheduleReadersShareOneSnapshotUntilAnotherReplicaImports()
    {
        await using var root = await database.CreateAppAsync();
        await using var replica = CreateApp(root);
        using var visitor = replica.CreateClient();
        using var editor = await SignInAsync(root, Permissions.ScheduleSetup);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        using var stream = new StreamReader(await visitor.GetStreamAsync("/events", ct));
        Assert.Equal("event: connection_established", await stream.ReadLineAsync(ct));

        var cache = replica.Services.GetRequiredService<ScheduleCache>();
        var reads = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => cache.ReadAsync(ct).AsTask())
        );
        Assert.All(reads, snapshot => Assert.Same(reads[0], snapshot));
        visitor.DefaultRequestHeaders.IfNoneMatch.ParseAdd(reads[0].ETag);
        using var unchanged = await visitor.GetAsync("/schedule", ct);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(reads[0].ETag, unchanged.Headers.ETag?.Tag);
        Assert.True(unchanged.Headers.CacheControl?.NoCache);

        await ImportAsync(editor);
        string? line;
        do
        {
            line = await stream.ReadLineAsync(ct);
            Assert.NotNull(line);
        } while (line != "event: schedule_updated");

        using var updated = await visitor.GetAsync("/schedule", ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotNull(updated.Headers.ETag);
        Assert.NotEqual(reads[0].ETag, updated.Headers.ETag.Tag, StringComparer.Ordinal);
        var schedule = await updated.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(9, schedule.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public async Task SchedulePermissionsAreSeparateAndOfflineWritesRequireMatchingIdentity()
    {
        await using var root = await database.CreateAppAsync();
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
                new { eventId = id, leadMinutes = 2 }
            ),
            HttpStatusCode.Forbidden,
            "ACCESS_DENIED"
        );
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await setup.PatchAsJsonAsync("/schedule/settings", new { changeoverSeconds = 42 })
            ).StatusCode
        );
        Assert.Equal(
            42,
            (await GetAsync(anonymous, "/config"))
                .GetProperty("scheduleChangeoverSeconds")
                .GetInt32()
        );
        Assert.Equal(
            42,
            (await GetAsync(setup, "/schedule/settings"))
                .GetProperty("changeoverSeconds")
                .GetInt32()
        );
        await ExpectErrorAsync(
            await setup.PatchAsJsonAsync(
                "/schedule/settings",
                new { announcementCooldownSeconds = 0 }
            ),
            HttpStatusCode.BadRequest,
            "VALIDATION_ERROR"
        );
    }

    [Fact]
    public async Task StageChangesSerializeRetriesRevalidateAndUndoInRunningOrder()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        using var editor = await SignInAsync(app, Permissions.Wildcard);
        using var visitor = app.CreateClient();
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
            await editor.PutAsJsonAsync("/schedule/current", new { eventId = block }),
            HttpStatusCode.NotFound,
            "EVENT_NOT_FOUND"
        );
        var requests = await Task.WhenAll(
            editor.PutAsJsonAsync("/schedule/current", new { eventId = first }),
            editor.PutAsJsonAsync("/schedule/current", new { eventId = first })
        );
        Assert.All(requests, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        using var changed = await visitor.GetAsync("/schedule");
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(etag, changed.Headers.ETag);
        var history = (await GetAsync(editor, "/schedule/changes")).GetProperty("scheduleChanges");
        var current = Assert.Single(history.EnumerateArray());
        var firstChange = current.GetProperty("id").GetGuid();
        Assert.Equal("set_as_current", current.GetProperty("type").GetString());
        Assert.True(current.GetProperty("nextEventChanged").GetBoolean());
        Assert.NotNull(current.GetProperty("user").GetProperty("username").GetString());
        var limited = await editor.DeleteAsync("/schedule/current");
        Assert.NotNull(limited.Headers.RetryAfter);
        await ExpectErrorAsync(limited, HttpStatusCode.TooManyRequests, "SCHEDULE_EDIT_TOO_FAST");

        _clock.Advance(TimeSpan.FromMinutes(1));
        await ExpectErrorAsync(
            await editor.PatchAsJsonAsync($"/schedule/{first}", new { isSkipped = true }),
            HttpStatusCode.BadRequest,
            "CURRENT_EVENT_NOT_ALLOWED"
        );
        await ExpectErrorAsync(
            await editor.PatchAsJsonAsync(
                $"/schedule/{second}",
                new { placeAfterEntryId = second }
            ),
            HttpStatusCode.BadRequest,
            "SAME_EVENTS_ARE_NOT_ALLOWED"
        );
        await ExpectErrorAsync(
            await editor.PatchAsJsonAsync(
                $"/schedule/{second}",
                new { isSkipped = true, placeAfterEntryId = first }
            ),
            HttpStatusCode.BadRequest,
            "VALIDATION_ERROR"
        );
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.PatchAsJsonAsync($"/schedule/{second}", new { isSkipped = true })
            ).StatusCode
        );
        Assert.Equal(
            JsonValueKind.Null,
            (await GetAsync(editor)).GetProperty("entries")[3].GetProperty("position").ValueKind
        );
        _clock.Advance(TimeSpan.FromMinutes(1));
        await ExpectErrorAsync(
            await editor.PutAsJsonAsync("/schedule/current", new { eventId = second }),
            HttpStatusCode.BadRequest,
            "SKIPPED_EVENT_NOT_ALLOWED"
        );

        var page = await GetAsync(editor, "/schedule/changes?limit=1");
        var skip = page.GetProperty("scheduleChanges")[0];
        Assert.True(skip.GetProperty("nextEventChanged").GetBoolean());
        var cursor = page.GetProperty("nextCursor").GetString();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.DeleteAsync($"/schedule/changes/{skip.GetProperty("id").GetGuid()}")
            ).StatusCode
        );
        var next = await GetAsync(editor, $"/schedule/changes?limit=1&cursor={cursor}");
        Assert.Equal(
            firstChange,
            next.GetProperty("scheduleChanges")[0].GetProperty("id").GetGuid()
        );
        Assert.Equal(JsonValueKind.Null, next.GetProperty("nextCursor").ValueKind);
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
                    new { placeAfterEntryId = (Guid?)null }
                )
            ).StatusCode
        );
        Assert.Equal(
            first,
            (await GetAsync(editor)).GetProperty("entries")[0].GetProperty("id").GetGuid()
        );
        var moved = (await GetAsync(editor, "/schedule/changes")).GetProperty("scheduleChanges")[0];
        Assert.Equal(block, moved.GetProperty("relatedEntry").GetProperty("id").GetGuid());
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
            (await editor.PutAsJsonAsync("/schedule/current", new { eventId = second })).StatusCode
        );
        await ExpectErrorAsync(
            await editor.DeleteAsync($"/schedule/changes/{firstChange}"),
            HttpStatusCode.Conflict,
            "OUTDATED_SCHEDULE_CHANGE"
        );
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await editor.DeleteAsync("/schedule/current")).StatusCode
        );
        Assert.Equal(
            JsonValueKind.Null,
            (await GetAsync(editor)).GetProperty("currentEventId").ValueKind
        );
        var clear = (await GetAsync(editor, "/schedule/changes")).GetProperty("scheduleChanges")[0];
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await editor.DeleteAsync($"/schedule/changes/{clear.GetProperty("id").GetGuid()}")
            ).StatusCode
        );
        Assert.Equal(second, (await GetAsync(editor)).GetProperty("currentEventId").GetGuid());
    }

    [Fact]
    public async Task ImportPreservesNumberedSubscriptionsAndReplacesBreaks()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        using var setup = await SignInAsync(app, Permissions.ScheduleSetup);
        using var subscriber = await SignInAsync(app);
        using var other = await SignInAsync(app);
        await ImportAsync(setup);
        var before = (await GetAsync(other)).GetProperty("entries");
        var number = before[2].GetProperty("id").GetGuid();
        var opening = before[0].GetProperty("id").GetGuid();
        const string path = "/schedule/subscriptions";
        var body = new { eventId = number, leadMinutes = 15 };
        await ExpectErrorAsync(
            await subscriber.PostAsJsonAsync(path, new { eventId = number, leadMinutes = 241 }),
            HttpStatusCode.BadRequest,
            "VALIDATION_ERROR"
        );
        await ExpectErrorAsync(
            await subscriber.PostAsJsonAsync(
                path,
                new { eventId = before[1].GetProperty("id"), leadMinutes = 1 }
            ),
            HttpStatusCode.NotFound,
            "EVENT_NOT_FOUND"
        );
        using var result = await subscriber.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        var id = (await result.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("subscriptionId")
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
                await subscriber.PostAsJsonAsync(path, new { eventId = opening, leadMinutes = 1 })
            ).StatusCode
        );
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "invalid.xlsx");
        using var rejected = await setup.PostAsync("/schedule/import", form);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("INVALID_SCHEDULE_FILE", problem.GetProperty("code").GetString());
        Assert.Equal("unreadable_file", problem.GetProperty("reason").GetString());
        Assert.Equal(
            Assert.Single(
                rejected.Headers.GetValues(RequestContextMiddlewareExtensions.RequestIdHeader)
            ),
            problem.GetProperty("requestId").GetString()
        );
        Assert.True(JsonElement.DeepEquals(before, (await GetAsync(other)).GetProperty("entries")));

        await ImportAsync(setup);
        var after = (await GetAsync(other)).GetProperty("entries");
        Assert.NotEqual(opening, after[0].GetProperty("id").GetGuid());
        Assert.Equal(before[1].GetProperty("id").GetGuid(), after[1].GetProperty("id").GetGuid());
        var subscription = Assert.Single(
            (await GetAsync(subscriber, path)).GetProperty("subscriptions").EnumerateArray()
        );
        Assert.Equal(id, subscription.GetProperty("id").GetGuid());
        Assert.Equal(15, subscription.GetProperty("leadMinutes").GetInt32());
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

    [Fact]
    public async Task LegacyOffsetCursorBreaksTimestampTiesById()
    {
        await using var app = await database.CreateAppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var timestamp = new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);
        var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
        db.ScheduleChanges.AddRange(
            new ScheduleChangeEntity { Id = first, CreatedAt = timestamp },
            new ScheduleChangeEntity { Id = second, CreatedAt = timestamp }
        );
        await db.SaveChangesAsync();

        // The previous codec stored the second row at noon with a +03:00 offset.
        const string cursor =
            "eyJ0IjoiMjAyNi0wMy0wMVQxMjowMDowMCswMzowMCIsImlkIjoiMDAwMDAwMDAtMDAwMC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAyIn0";
        using var editor = await SignInAsync(app, Permissions.ScheduleManage);
        var page = await GetAsync(editor, $"/schedule/changes?limit=1&cursor={cursor}");
        Assert.Equal(first, page.GetProperty("scheduleChanges")[0].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
    }

    [Theory]
    [InlineData(201, "cursor")]
    [InlineData(3, "limit")]
    public async Task InvalidSchedulePagePreservesFieldPrecedence(int length, string field)
    {
        await using var app = await database.CreateAppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var changes = scope.ServiceProvider.GetRequiredService<ScheduleChanges>();
        var error = await Assert.ThrowsAsync<InputValidationException>(() =>
            changes.ListAsync(0, new string('x', length), CancellationToken.None)
        );
        Assert.Equal("Invalid value.", Assert.Single(error.Errors[field]));
    }
}
