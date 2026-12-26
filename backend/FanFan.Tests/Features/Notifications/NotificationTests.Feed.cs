using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace FanFan.Tests;

public sealed partial class NotificationTests
{
    [Fact]
    public async Task FeedPaginationUnreadCountAndMarkReadAreUserScoped()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (alice, aliceId, _, _) = await SignInAsync(app);
        var (bob, bobId, _, _) = await SignInAsync(app);
        using var anonymous = app.CreateClient();

        await ExpectErrorAsync(
            await anonymous.GetAsync("/notifications"),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );

        var baseTime = DateTimeOffset.UtcNow.AddMinutes(-10);
        var aliceIds = new[]
        {
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
        };
        var bobNotifId = Guid.CreateVersion7();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            for (var i = 0; i < aliceIds.Length; i++)
            {
                db.Notifications.Add(
                    new NotificationEntity
                    {
                        Id = aliceIds[i],
                        UserId = aliceId,
                        Title = $"T{i}",
                        Body = $"B{i}",
                        Type = NotificationType.Default,
                        CreatedAt = baseTime.AddSeconds(i),
                        UpdatedAt = baseTime.AddSeconds(i),
                    }
                );
            }

            db.Notifications.Add(
                new NotificationEntity
                {
                    Id = bobNotifId,
                    UserId = bobId,
                    Title = "Bob",
                    Body = "Secret",
                    Type = NotificationType.Message,
                    CreatedAt = baseTime,
                    UpdatedAt = baseTime,
                }
            );
            await db.SaveChangesAsync();
        }

        var countBefore = await alice.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        Assert.Equal(3, countBefore.GetProperty("count").GetInt32());

        var page1 = await alice.GetFromJsonAsync<JsonElement>("/notifications?limit=2");
        Assert.Equal(2, page1.GetProperty("notifications").GetArrayLength());
        var cursor = page1.GetProperty("nextCursor").GetString();
        Assert.NotNull(cursor);

        var page2 = await alice.GetFromJsonAsync<JsonElement>(
            $"/notifications?limit=2&cursor={Uri.EscapeDataString(cursor!)}"
        );
        Assert.Equal(1, page2.GetProperty("notifications").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);

        // Attempt to mark own notification AND Bob's notification read.
        var markResponse = await alice.PostAsJsonAsync(
            "/notifications/mark-read",
            new { notificationIds = new[] { aliceIds[0], bobNotifId } }
        );
        Assert.Equal(HttpStatusCode.NoContent, markResponse.StatusCode);

        var aliceCount = await alice.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        var bobCount = await bob.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        Assert.Equal(2, aliceCount.GetProperty("count").GetInt32());
        Assert.Equal(1, bobCount.GetProperty("count").GetInt32());

        var markAll = await alice.PostAsync("/notifications/mark-all-read", null);
        Assert.Equal(HttpStatusCode.NoContent, markAll.StatusCode);
        var aliceZero = await alice.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        Assert.Equal(0, aliceZero.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task TestNotificationEnforcesCooldown()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (client, _, _, _) = await SignInAsync(app);

        var first = await client.PostAsync("/notifications/test", null);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var second = await client.PostAsync("/notifications/test", null);
        Assert.True(second.Headers.Contains("Retry-After"));
        await ExpectErrorAsync(
            second,
            HttpStatusCode.TooManyRequests,
            ErrorCodes.TestNotificationTooFast
        );
    }

    [Fact]
    public async Task SseDeliversNotificationCreatedOnlyToRecipient()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);

        var (alice, aliceId, _, _) = await SignInAsync(app);
        var (bob, bobId, _, _) = await SignInAsync(app);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        using var aliceReader = new StreamReader(await alice.GetStreamAsync("/events", ct));
        using var bobReader = new StreamReader(await bob.GetStreamAsync("/events", ct));
        await SseFrames.ReadFrameAsync(aliceReader, "connection_established", ct);
        await SseFrames.ReadFrameAsync(bobReader, "connection_established", ct);

        await using var scope = app.Services.CreateAsyncScope();
        var fanOut = scope.ServiceProvider.GetRequiredService<NotificationFanOut>();
        var aliceMessage = Guid.CreateVersion7();
        var bobMessage = Guid.CreateVersion7();
        await fanOut.ExecuteAsync(
            [
                new NewNotificationItem(
                    aliceMessage,
                    aliceId,
                    "Личное",
                    "Только для Алисы",
                    NotificationType.Message,
                    "/notifications",
                    null
                ),
            ],
            ct: ct
        );
        var first = await SseFrames.ReadFrameAsync(aliceReader, "notification_created", ct);
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.False(
            await db.NotificationDeliveries.AnyAsync(d => d.NotificationId == aliceMessage)
        );
        Assert.Equal(aliceMessage, first.GetProperty("id").GetGuid());
        Assert.Equal("Только для Алисы", first.GetProperty("body").GetString());

        await fanOut.ExecuteAsync(
            [
                new NewNotificationItem(
                    bobMessage,
                    bobId,
                    "Личное",
                    "Только для Боба",
                    NotificationType.Message,
                    "/notifications",
                    null
                ),
            ],
            ct: ct
        );
        var second = await SseFrames.ReadFrameAsync(bobReader, "notification_created", ct);
        Assert.Equal(bobMessage, second.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task LiveEventsClosesClientStreamsWhenBatchDispatchFails()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);

        var dbOptions = app.Services.GetRequiredService<IOptions<DatabaseOptions>>();
        // Omit FanFanDbContext from this scope factory so batch reads fail deterministically.
        await using var brokenServices = new ServiceCollection().BuildServiceProvider();
        var scopes = brokenServices.GetRequiredService<IServiceScopeFactory>();
        var streams = new LiveEventStreams(scopes);
        using var liveEvents = new LiveEvents(
            dbOptions,
            streams,
            new NotificationBatchDispatcher(scopes, streams, NullLogger<LiveEvents>.Instance),
            app.Services.GetRequiredService<ScheduleCache>(),
            app.Services.GetRequiredService<PublicConfigCache>(),
            NullLogger<LiveEvents>.Instance
        );

        using var stopCts = new CancellationTokenSource();
        await liveEvents.StartAsync(stopCts.Token);
        try
        {
            var httpContext = new DefaultHttpContext
            {
                RequestAborted = stopCts.Token,
                RequestServices = app.Services,
            };
            httpContext.Response.Body = new MemoryStream();
            var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
            var streamTask = streams.Stream(httpContext, lifetime).ExecuteAsync(httpContext);

            await WaitUntilAsync(() => Task.FromResult(httpContext.Response.Body.Length > 0));

            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
                var signal = JsonSerializer.Serialize(new { batch_id = Guid.CreateVersion7() });
                await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})");
            }

            await streamTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(stopCts.IsCancellationRequested);
        }
        finally
        {
            await stopCts.CancelAsync();
            await liveEvents.StopAsync(CancellationToken.None);
        }
    }
}
