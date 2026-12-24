using System.Net;
using System.Text.Json;
using FanFan.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class VotingTests(PostgresFixture database)
{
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

        await TestUser.SignInAsync(db, client, user, token);
        return (client, user.Id, username);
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
}
