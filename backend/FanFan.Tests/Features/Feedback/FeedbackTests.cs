using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class FeedbackTests(PostgresFixture database)
{
    private static readonly JsonSerializerOptions Json = FanFanJson.DefaultOptions;

    [Fact]
    public async Task FeedbackSubmissionSupportsAuthValidationReplayAndConflict()
    {
        await using var app = await database.CreateAppAsync();
        using var anon = app.CreateClient();
        var unauth = await anon.PostAsJsonAsync("/feedback", new { text = "Hello" }, Json);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        UserEntity author;
        UserEntity other;
        using var authorClient = app.CreateClient();
        using var otherClient = app.CreateClient();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            author = new UserEntity { Username = $"fb_a_{Guid.NewGuid():N}"[..16] };
            other = new UserEntity { Username = $"fb_b_{Guid.NewGuid():N}"[..16] };
            db.Users.AddRange(author, other);
            await db.SaveChangesAsync();
            await TestUser.SignInAsync(db, authorClient, author, $"tok_a_{Guid.NewGuid():N}");
            await TestUser.SignInAsync(db, otherClient, other, $"tok_b_{Guid.NewGuid():N}");
        }

        var invalidUuid = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { feedbackId = Guid.NewGuid(), text = "Bad uuid" },
            Json
        );
        Assert.Equal(HttpStatusCode.BadRequest, invalidUuid.StatusCode);

        var emptyText = await authorClient.PostAsJsonAsync("/feedback", new { text = "" }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, emptyText.StatusCode);
        var emptyError = (await emptyText.Content.ReadFromJsonAsync<JsonElement>(Json));
        Assert.Equal(
            "tooShort",
            emptyError.GetProperty("errors").GetProperty("text")[0].GetString()
        );
        Assert.Equal(
            1,
            emptyError.GetProperty("limits").GetProperty("text").GetProperty("minLength").GetInt32()
        );

        var tooLong = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { text = new string('a', 2001) },
            Json
        );
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var tooLongError = (await tooLong.Content.ReadFromJsonAsync<JsonElement>(Json));
        Assert.Equal(
            "tooLong",
            tooLongError.GetProperty("errors").GetProperty("text")[0].GetString()
        );
        Assert.Equal(
            2000,
            tooLongError
                .GetProperty("limits")
                .GetProperty("text")
                .GetProperty("maxLength")
                .GetInt32()
        );

        var emojiTooLong = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { text = string.Concat(Enumerable.Repeat("😀", 2001)) },
            Json
        );
        Assert.Equal(HttpStatusCode.BadRequest, emojiTooLong.StatusCode);
        var emojiTooLongError = (await emojiTooLong.Content.ReadFromJsonAsync<JsonElement>(Json));
        Assert.Equal(
            "tooLong",
            emojiTooLongError.GetProperty("errors").GetProperty("text")[0].GetString()
        );
        Assert.Equal(
            2000,
            emojiTooLongError
                .GetProperty("limits")
                .GetProperty("text")
                .GetProperty("maxLength")
                .GetInt32()
        );

        var emojiOk = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { text = string.Concat(Enumerable.Repeat("😀", 1500)) },
            Json
        );
        Assert.Equal(HttpStatusCode.Created, emojiOk.StatusCode);

        var whitespaceId = Guid.CreateVersion7();
        var whitespaceOk = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { feedbackId = whitespaceId, text = "   " },
            Json
        );
        Assert.Equal(HttpStatusCode.Created, whitespaceOk.StatusCode);

        var unknownField = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { text = "Hi", extra = 1 },
            Json
        );
        Assert.Equal(HttpStatusCode.BadRequest, unknownField.StatusCode);

        var feedbackId = Guid.CreateVersion7();
        var created = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { feedbackId = feedbackId, text = "  Great festival!  " },
            Json
        );
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(feedbackId, createdBody.GetProperty("feedbackId").GetGuid());

        // Identical retry is idempotent.
        var replay = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { feedbackId = feedbackId, text = "  Great festival!  " },
            Json
        );
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(feedbackId, replayBody.GetProperty("feedbackId").GetGuid());

        // Different text for the same ID conflicts.
        var changedText = await authorClient.PostAsJsonAsync(
            "/feedback",
            new { feedbackId = feedbackId, text = "Different" },
            Json
        );
        Assert.Equal(HttpStatusCode.Conflict, changedText.StatusCode);
        Assert.Equal(
            ErrorCodes.FeedbackAlreadyExists,
            (await changedText.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("code")
                .GetString()
        );

        // Same ID and text from another author conflicts.
        var otherAuthor = await otherClient.PostAsJsonAsync(
            "/feedback",
            new { feedbackId = feedbackId, text = "  Great festival!  " },
            Json
        );
        Assert.Equal(HttpStatusCode.Conflict, otherAuthor.StatusCode);
        Assert.Equal(
            ErrorCodes.FeedbackAlreadyExists,
            (await otherAuthor.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("code")
                .GetString()
        );

        await using var checkScope = app.Services.CreateAsyncScope();
        var checkDb = checkScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var saved = await checkDb.Feedback.SingleAsync(f => f.Id == feedbackId);
        Assert.Equal("  Great festival!  ", saved.Text);
        Assert.Equal(author.Id, saved.UserId);
        var savedWhitespace = await checkDb.Feedback.SingleAsync(f => f.Id == whitespaceId);
        Assert.Equal("   ", savedWhitespace.Text);
    }

    [Fact]
    public async Task FeedbackListingRequiresPermissionAndPaginatesNewestFirst()
    {
        await using var app = await database.CreateAppAsync();
        UserEntity visitor;
        using var visitorClient = app.CreateClient();
        using var readerClient = app.CreateClient();
        var baseTime = new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.CreateVersion7()).ToArray();

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            visitor = new UserEntity { Username = $"fb_v_{Guid.NewGuid():N}"[..16] };
            var reader = new UserEntity
            {
                Username = $"fb_r_{Guid.NewGuid():N}"[..16],
                Role = "organizer",
            };
            db.Users.AddRange(visitor, reader);
            db.UserPermissions.Add(
                new UserPermissionEntity
                {
                    UserId = reader.Id,
                    Permission = Permissions.FeedbackRead,
                }
            );
            for (var i = 0; i < ids.Length; i++)
            {
                db.Feedback.Add(
                    new FeedbackEntity
                    {
                        Id = ids[i],
                        UserId = visitor.Id,
                        Text = $"note-{i}",
                        CreatedAt = baseTime.AddMinutes(i),
                    }
                );
            }

            await db.SaveChangesAsync();
            await TestUser.SignInAsync(db, visitorClient, visitor, $"tok_v_{Guid.NewGuid():N}");
            await TestUser.SignInAsync(db, readerClient, reader, $"tok_r_{Guid.NewGuid():N}");
        }

        var forbidden = await visitorClient.GetAsync("/feedback");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var badCursor = await readerClient.GetAsync("/feedback?cursor=not-a-valid-cursor");
        Assert.Equal(HttpStatusCode.BadRequest, badCursor.StatusCode);
        Assert.Equal(
            ErrorCodes.InvalidPageCursor,
            (await badCursor.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("code")
                .GetString()
        );

        var page1 = await readerClient.GetFromJsonAsync<JsonElement>("/feedback?limit=2", Json);
        var items1 = page1.GetProperty("feedback").EnumerateArray().ToArray();
        Assert.Equal(2, items1.Length);
        Assert.Equal(ids[2], items1[0].GetProperty("id").GetGuid());
        Assert.Equal(ids[1], items1[1].GetProperty("id").GetGuid());
        Assert.Equal(visitor.Id, items1[0].GetProperty("user").GetProperty("id").GetGuid());
        var cursor = page1.GetProperty("nextCursor").GetString();
        Assert.NotNull(cursor);

        var page2 = await readerClient.GetFromJsonAsync<JsonElement>(
            $"/feedback?limit=2&cursor={Uri.EscapeDataString(cursor)}",
            Json
        );
        var items2 = page2.GetProperty("feedback").EnumerateArray().ToArray();
        Assert.Single(items2);
        Assert.Equal(ids[0], items2[0].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);
    }
}
