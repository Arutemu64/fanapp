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

public sealed class UserAdminTests(AccountDatabaseFixture database)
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

    private static async Task<(HttpClient Client, Guid UserId)> SignInAsync(
        WebApplicationFactory<Program> app,
        string role = "visitor",
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "u" + token[..12], Role = role };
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
    public async Task UserAdminPermissionsAreEnforcedStrictly()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        using var anonymous = app.CreateClient();
        var (reader, readerId) = await SignInAsync(app, "organizer", Permissions.UsersRead);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.UsersManage);
        using var _r = reader;
        using var _m = manager;

        await ExpectErrorAsync(
            await anonymous.GetAsync("/users"),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );
        await ExpectErrorAsync(
            await manager.GetAsync("/users"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await reader.PutAsJsonAsync($"/users/{readerId}/role", new { role = "volunteer" }),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await manager.PutAsync(
                $"/users/{readerId}/permissions/{Permissions.ScheduleManage}",
                null
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await manager.DeleteAsync(
                $"/users/{readerId}/permissions/{Permissions.ScheduleManage}"
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
    }

    [Fact]
    public async Task ListAndGetUsersFilterByRoleTicketAndSearch()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        var (reader, _) = await SignInAsync(app, "organizer", Permissions.UsersRead);
        using var _r = reader;

        var tag = Guid.NewGuid().ToString("N")[..6];
        var barcode = "ADM-" + tag;
        Guid targetId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var withTicket = new UserEntity
            {
                Username = "ticketed_" + tag,
                Email = $"ticketed_{tag}@example.org",
                Role = "participant",
                Permissions =
                {
                    new UserPermissionEntity { Permission = Permissions.TicketsManage },
                },
                SocialIdentities =
                {
                    new SocialIdentityEntity
                    {
                        Provider = "telegram",
                        Subject = "tg-" + tag,
                        ProviderUserId = 424242,
                    },
                },
            };
            var withoutTicket = new UserEntity { Username = "plain_" + tag, Role = "visitor" };
            db.Users.AddRange(withTicket, withoutTicket);
            db.Tickets.Add(
                new TicketEntity
                {
                    Barcode = barcode,
                    Role = "participant",
                    UsedByUser = withTicket,
                }
            );
            await db.SaveChangesAsync();
            targetId = withTicket.Id;
        }

        var byTicket = await reader.GetFromJsonAsync<JsonElement>(
            $"/users?q={Uri.EscapeDataString(barcode)}&has_ticket=true&role=participant"
        );
        Assert.Equal(1, byTicket.GetProperty("total").GetInt32());
        var item = Assert.Single(byTicket.GetProperty("users").EnumerateArray());
        Assert.Equal(targetId, item.GetProperty("id").GetGuid());
        Assert.Equal(barcode, item.GetProperty("ticket_barcode").GetString());

        var without = await reader.GetFromJsonAsync<JsonElement>(
            $"/users?q={Uri.EscapeDataString(tag)}&has_ticket=false"
        );
        Assert.Equal(1, without.GetProperty("total").GetInt32());

        var details = await reader.GetFromJsonAsync<JsonElement>($"/users/{targetId}");
        Assert.Equal(barcode, details.GetProperty("ticket_barcode").GetString());
        var social = Assert.Single(details.GetProperty("social_links").EnumerateArray());
        Assert.Equal("telegram", social.GetProperty("provider").GetString());
        Assert.Equal("424242", social.GetProperty("id").GetString());
        var permission = Assert.Single(details.GetProperty("permissions").EnumerateArray());
        Assert.Equal(Permissions.TicketsManage, permission.GetString());

        await ExpectErrorAsync(
            await reader.GetAsync($"/users/{Guid.NewGuid()}"),
            HttpStatusCode.NotFound,
            ErrorCodes.UserNotFound
        );
    }

    [Fact]
    public async Task RolePermissionAndTicketUnlinkFollowGuardsAndIdempotency()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root);
        var (superuser, superuserId) = await SignInAsync(app, "organizer", Permissions.Wildcard);
        var (target, targetId) = await SignInAsync(app, "visitor");
        using var _s = superuser;
        using var _t = target;

        await ExpectErrorAsync(
            await superuser.PutAsJsonAsync($"/users/{superuserId}/role", new { role = "visitor" }),
            HttpStatusCode.BadRequest,
            ErrorCodes.CannotChangeOwnAccess
        );

        await ExpectErrorAsync(
            await superuser.PutAsJsonAsync(
                $"/users/{Guid.NewGuid()}/role",
                new { role = "volunteer" }
            ),
            HttpStatusCode.NotFound,
            ErrorCodes.UserNotFound
        );

        using var setRole = await superuser.PutAsJsonAsync(
            $"/users/{targetId}/role",
            new { role = "volunteer" }
        );
        Assert.Equal(HttpStatusCode.NoContent, setRole.StatusCode);

        // Wildcard cannot be granted or revoked over HTTP.
        await ExpectErrorAsync(
            await superuser.PutAsync($"/users/{targetId}/permissions/%2A", null),
            HttpStatusCode.BadRequest,
            ErrorCodes.PermissionNotAssignable
        );
        await ExpectErrorAsync(
            await superuser.PutAsync(
                $"/users/{superuserId}/permissions/{Permissions.ScheduleManage}",
                null
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.CannotChangeOwnAccess
        );

        using var grant1 = await superuser.PutAsync(
            $"/users/{targetId}/permissions/{Permissions.ScheduleManage}",
            null
        );
        using var grant2 = await superuser.PutAsync(
            $"/users/{targetId}/permissions/{Permissions.ScheduleManage}",
            null
        );
        Assert.Equal(HttpStatusCode.NoContent, grant1.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, grant2.StatusCode);

        using var revoke1 = await superuser.DeleteAsync(
            $"/users/{targetId}/permissions/{Permissions.ScheduleManage}"
        );
        using var revoke2 = await superuser.DeleteAsync(
            $"/users/{targetId}/permissions/{Permissions.ScheduleManage}"
        );
        Assert.Equal(HttpStatusCode.NoContent, revoke1.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, revoke2.StatusCode);

        var barcode = "UNLINK-" + Guid.NewGuid().ToString("N")[..6];
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.Tickets.Add(
                new TicketEntity
                {
                    Barcode = barcode,
                    Role = "participant",
                    UsedByUserId = targetId,
                }
            );
            await db.SaveChangesAsync();
        }

        using var unlink1 = await superuser.DeleteAsync($"/users/{targetId}/ticket");
        using var unlink2 = await superuser.DeleteAsync($"/users/{targetId}/ticket");
        Assert.Equal(HttpStatusCode.NoContent, unlink1.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, unlink2.StatusCode);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var ticket = await db.Tickets.SingleAsync(t => t.Barcode == barcode);
            var user = await db.Users.SingleAsync(u => u.Id == targetId);
            Assert.Null(ticket.UsedByUserId);
            // Role stays unchanged on unlink.
            Assert.Equal("volunteer", user.Role);
        }
    }
}
