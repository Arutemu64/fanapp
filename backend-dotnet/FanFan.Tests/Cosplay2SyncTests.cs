using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Sync;
using FanFan.Api.Features.Users;
using FanFan.Api.Integrations.Cosplay2;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Xunit;

namespace FanFan.Tests;

public sealed class Cosplay2SyncTests(AccountDatabaseFixture database)
    : IClassFixture<AccountDatabaseFixture>
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(responder(request));
    }

    private sealed class FakeCosplay2Client : ICosplay2Client
    {
        public List<ExternalNomination> Nominations { get; set; } = [];
        public List<ExternalParticipant> Participants { get; set; } = [];

        public Task<IReadOnlyList<ExternalNomination>> FetchNominationsAsync(
            CancellationToken ct
        ) => Task.FromResult<IReadOnlyList<ExternalNomination>>(Nominations.ToList());

        public Task<IReadOnlyList<ExternalParticipant>> FetchParticipantsAsync(
            CancellationToken ct
        ) => Task.FromResult<IReadOnlyList<ExternalParticipant>>(Participants.ToList());
    }

    private WebApplicationFactory<Program> CreateApp(
        WebApplicationFactory<Program> root,
        ICosplay2Client fakeClient
    ) =>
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
                services.PostConfigure<FanFanOptions>(options =>
                {
                    options.Cosplay2.EventId = "1";
                    options.Cosplay2.Subdomain = "test-event";
                    options.Cosplay2.ApiKey = "test-key";
                    options.Cosplay2.ApiSecret = "test-secret";
                });
                services.RemoveAll<ICosplay2Client>();
                services.AddSingleton(fakeClient);
            })
        );

    private static async Task<(HttpClient Client, Guid UserId)> SignInAsync(
        WebApplicationFactory<Program> app,
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "c" + token[..12], Role = "organizer" };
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
        return (client, user.Id);
    }

    private static async Task ResetVotingAndSyncAsync(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db.Votes.ExecuteDeleteAsync();
        await db.Participants.ExecuteDeleteAsync();
        await db.Nominations.ExecuteDeleteAsync();
        await db.SyncRuns.Where(r => r.Source == SyncSource.Cosplay2).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Cosplay2ClientSendsHeadersAndFiltersApprovedRequests()
    {
        using var handler = new StubHttpHandler(request =>
        {
            Assert.Equal("test-event.cosplay2.ru", request.RequestUri?.Host);
            Assert.Equal("test-key", request.Headers.GetValues("X-API-Key").Single());
            Assert.Equal("test-secret", request.Headers.GetValues("X-API-Secret").Single());
            var json = request.RequestUri!.AbsolutePath switch
            {
                "/api/topics/get_list" => """[{"id":1,"card_code":"A1","title":"Solo"}]""",
                "/api/topics/get_all_requests" => """
                    [
                        {"id":10,"topic_id":1,"voting_number":1,"voting_title":"Hero","status":"approved"},
                        {"id":11,"topic_id":1,"voting_number":2,"voting_title":"Pending","status":"pending"},
                        {"id":12,"topic_id":1,"voting_number":null,"voting_title":"","status":"approved"},
                        {"id":13,"topic_id":1,"voting_number":null,"voting_title":null,"status":"approved"}
                    ]
                    """,
                _ => throw new InvalidOperationException(
                    $"Unexpected path {request.RequestUri.AbsolutePath}"
                ),
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });
        using var http = new HttpClient(handler);
        var options = Options.Create(
            new FanFanOptions
            {
                Cosplay2 = new Cosplay2Options
                {
                    EventId = "1",
                    Subdomain = "test-event",
                    ApiKey = "test-key",
                    ApiSecret = "test-secret",
                },
            }
        );
        var client = new Cosplay2Client(http, options);

        var nominations = await client.FetchNominationsAsync(CancellationToken.None);
        var participants = await client.FetchParticipantsAsync(CancellationToken.None);

        Assert.Equal([new ExternalNomination(1, "A1", "Solo")], nominations);
        Assert.Equal([new ExternalParticipant(10, 1, 1, "Hero")], participants);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MoveParticipantOutOfRemovedNominationPreservesOrProtectsVotes(bool conflict)
    {
        var fake = new FakeCosplay2Client
        {
            Nominations =
            [
                new ExternalNomination(1, "a", "Номинация А"),
                new ExternalNomination(2, "b", "Номинация Б"),
            ],
            Participants =
            [
                new ExternalParticipant(1, 1, 1, "Участник А"),
                new ExternalParticipant(2, 2, 2, "Участник Б"),
            ],
        };

        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root, fake);
        await ResetVotingAndSyncAsync(app);
        var (_, userId) = await SignInAsync(app, Permissions.SyncRun);

        Guid originalId;
        Guid otherId;
        Guid voteId;
        Guid originalNominationId;
        Guid otherNominationId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
            Assert.True(
                await executor.ExecuteCosplaySyncAsync(null, userId, CancellationToken.None)
            );

            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var original = await db.Participants.SingleAsync(p => p.Cosplay2Id == 1);
            var other = await db.Participants.SingleAsync(p => p.Cosplay2Id == 2);
            originalId = original.Id;
            otherId = other.Id;
            originalNominationId = original.NominationId;
            otherNominationId = other.NominationId;

            var vote = new VoteEntity
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                ParticipantId = original.Id,
                NominationId = original.NominationId,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            voteId = vote.Id;
            db.Votes.Add(vote);
            if (conflict)
            {
                db.Votes.Add(
                    new VoteEntity
                    {
                        Id = Guid.CreateVersion7(),
                        UserId = userId,
                        ParticipantId = other.Id,
                        NominationId = other.NominationId,
                        CreatedAt = DateTimeOffset.UtcNow,
                    }
                );
            }

            await db.SaveChangesAsync();
        }

        // Remove nomination 1, reuse its code/title on nomination 3 (tests deferrable uniqueness), move participant 1 into nomination 2.
        fake.Nominations =
        [
            new ExternalNomination(2, "b", "Номинация Б"),
            new ExternalNomination(3, "a", "Номинация А"),
        ];
        fake.Participants =
        [
            new ExternalParticipant(1, 2, 1, "Участник А"),
            new ExternalParticipant(2, 2, 2, "Участник Б"),
        ];

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
            var ok = await executor.ExecuteCosplaySyncAsync(null, userId, CancellationToken.None);
            Assert.Equal(!conflict, ok);

            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var latestRun = await db
                .SyncRuns.Where(r => r.Source == SyncSource.Cosplay2)
                .OrderByDescending(r => r.CreatedAt)
                .FirstAsync();
            Assert.Equal(
                conflict ? SyncRunStatus.Failed : SyncRunStatus.Finished,
                latestRun.Status
            );
            if (conflict)
            {
                Assert.Contains("Cosplay2", latestRun.Error, StringComparison.Ordinal);
            }

            var userVotes = await db.Votes.Where(v => v.UserId == userId).ToListAsync();
            Assert.Equal(conflict ? 2 : 1, userVotes.Count);
            var movedVote = userVotes.Single(v => v.Id == voteId);
            Assert.Equal(originalId, movedVote.ParticipantId);
            Assert.Equal(
                conflict ? originalNominationId : otherNominationId,
                movedVote.NominationId
            );
            Assert.Equal(otherId, (await db.Participants.SingleAsync(p => p.Cosplay2Id == 2)).Id);
        }
    }

    [Fact]
    public async Task EmptyParticipantsKeepsExistingRecordsAndCliRunsCosplay2Sync()
    {
        var fake = new FakeCosplay2Client
        {
            Nominations = [new ExternalNomination(1, "a", "А")],
            Participants = [new ExternalParticipant(1, 1, 1, "А")],
        };

        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root, fake);
        await ResetVotingAndSyncAsync(app);
        var (client, _) = await SignInAsync(app, Permissions.SyncRun);
        using var _c = client;

        var sources = await client.GetFromJsonAsync<JsonElement>("/sync/sources");
        var cosplaySource = sources
            .GetProperty("sources")
            .EnumerateArray()
            .Single(s => s.GetProperty("source").GetString() == "cosplay2");
        Assert.True(cosplaySource.GetProperty("available").GetBoolean());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                app.Services,
                ["sync", "cosplay2"],
                output: stdout,
                error: stderr
            )
        );
        Assert.Contains("Cosplay2 sync finished", stdout.ToString(), StringComparison.Ordinal);

        // Empty participant snapshot preserves existing participant and its nomination.
        fake.Nominations = [new ExternalNomination(2, "b", "Б")];
        fake.Participants = [];
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                app.Services,
                ["sync", "cosplay2"],
                output: stdout,
                error: stderr
            )
        );

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.True(await db.Participants.AnyAsync(p => p.Cosplay2Id == 1));
        Assert.True(await db.Nominations.AnyAsync(n => n.Cosplay2Id == 1));
    }

    [Fact]
    public async Task SwappingTwoParticipantsWithVotesSucceedsWithDeferredUniqueness()
    {
        var fake = new FakeCosplay2Client
        {
            Nominations =
            [
                new ExternalNomination(1, "a", "Номинация А"),
                new ExternalNomination(2, "b", "Номинация Б"),
            ],
            Participants =
            [
                new ExternalParticipant(1, 1, 1, "Участник 1"),
                new ExternalParticipant(2, 2, 1, "Участник 2"),
            ],
        };

        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root, fake);
        await ResetVotingAndSyncAsync(app);
        var (_, userId) = await SignInAsync(app, Permissions.SyncRun);

        Guid nomAId;
        Guid nomBId;
        Guid p1Id;
        Guid p2Id;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
            Assert.True(
                await executor.ExecuteCosplaySyncAsync(null, userId, CancellationToken.None)
            );

            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var p1 = await db.Participants.SingleAsync(p => p.Cosplay2Id == 1);
            var p2 = await db.Participants.SingleAsync(p => p.Cosplay2Id == 2);
            p1Id = p1.Id;
            p2Id = p2.Id;
            nomAId = p1.NominationId;
            nomBId = p2.NominationId;

            db.Votes.AddRange(
                new VoteEntity
                {
                    Id = Guid.CreateVersion7(),
                    UserId = userId,
                    ParticipantId = p1.Id,
                    NominationId = p1.NominationId,
                    CreatedAt = DateTimeOffset.UtcNow,
                },
                new VoteEntity
                {
                    Id = Guid.CreateVersion7(),
                    UserId = userId,
                    ParticipantId = p2.Id,
                    NominationId = p2.NominationId,
                    CreatedAt = DateTimeOffset.UtcNow,
                }
            );
            await db.SaveChangesAsync();
        }

        // Swap both participants across nominations; the user's votes stay valid once both moves apply.
        fake.Participants =
        [
            new ExternalParticipant(1, 2, 1, "Участник 1"),
            new ExternalParticipant(2, 1, 1, "Участник 2"),
        ];

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
            Assert.True(
                await executor.ExecuteCosplaySyncAsync(null, userId, CancellationToken.None)
            );

            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var votes = await db
                .Votes.Where(v => v.UserId == userId)
                .ToDictionaryAsync(v => v.ParticipantId);
            Assert.Equal(2, votes.Count);
            Assert.Equal(nomBId, votes[p1Id].NominationId);
            Assert.Equal(nomAId, votes[p2Id].NominationId);
        }
    }
}
