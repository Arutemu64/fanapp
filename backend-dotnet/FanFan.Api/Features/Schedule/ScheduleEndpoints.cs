using System.Security.Cryptography;
using System.Text.Json;
using FanFan.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace FanFan.Api.Features.Schedule;

public static class ScheduleEndpoints
{
    public static void MapScheduleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var schedule = endpoints.MapGroup("/schedule").WithTags("Schedule");
        schedule
            .MapGet("", GetScheduleAsync)
            .AllowAnonymous()
            .WithName("get_schedule")
            .WithContract(ScheduleResponses.GetSchedule)
            .Produces<ScheduleDto>()
            .Produces(StatusCodes.Status304NotModified);

        MapSetup(schedule.MapGroup("").RequireAuthorization(AuthorizationPolicies.ScheduleSetup));
        MapManagement(
            schedule.MapGroup("").RequireAuthorization(AuthorizationPolicies.ScheduleManage)
        );
        MapSubscriptions(schedule.MapGroup("/subscriptions").RequireAuthorization());
    }

    private static async Task<IResult> GetScheduleAsync(
        HttpContext context,
        ScheduleService service,
        CancellationToken ct
    )
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            await service.ReadAsync(ct),
            FanFanJson.DefaultOptions
        );
        var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(payload))}\"";
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.ETag = etag;
        foreach (var tag in context.Request.GetTypedHeaders().IfNoneMatch)
        {
            if (tag.Tag == "*" || tag.Tag == etag)
            {
                return TypedResults.StatusCode(StatusCodes.Status304NotModified);
            }
        }

        return TypedResults.Bytes(payload, "application/json");
    }

    private static void MapSetup(RouteGroupBuilder setup)
    {
        setup
            .MapPost(
                "/import",
                async (HttpRequest request, ScheduleEditor editor, CancellationToken ct) =>
                {
                    var rows = await ScheduleSpreadsheet.ReadAsync(request, ct);
                    await editor.ImportAsync(rows, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<ImportScheduleForm>("multipart/form-data")
            .WithName("import_schedule")
            .Produces<InvalidScheduleFileProblem>(400, ProblemResponseWriter.MediaType);

        setup
            .MapGet("/settings", async (ScheduleService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetSettingsAsync(ct))
            )
            .WithName("get_schedule_settings");

        setup
            .MapPatch(
                "/settings",
                async (HttpContext context, ScheduleService service, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateScheduleSettingsInput>(
                            context,
                            ct
                        );
                    await service.UpdateSettingsAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateScheduleSettingsInput>("application/json")
            .WithName("update_schedule_settings");
    }

    private static void MapManagement(RouteGroupBuilder manage)
    {
        manage
            .MapPut(
                "/current",
                async (HttpContext context, ScheduleEditor editor, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<SetCurrentScheduleEventBody>(
                            context,
                            ct
                        );
                    await editor.SetCurrentAsync(input.EventId, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<SetCurrentScheduleEventBody>("application/json")
            .WithName("set_current_event")
            .WithContract(ScheduleResponses.SetCurrentEvent);

        manage
            .MapDelete("/current", async (ScheduleEditor editor, CancellationToken ct) =>
            {
                await editor.SetCurrentAsync(null, ct);
                return TypedResults.NoContent();
            })
            .WithName("clear_current_event")
            .WithContract(ScheduleResponses.ClearCurrentEvent);

        manage
            .MapPatch(
                "/{event_id}",
                async (
                    [FromRoute(Name = "event_id")] Guid eventId,
                    HttpContext context,
                    ScheduleEditor editor,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateScheduleEventBody>(
                            context,
                            ct
                        );
                    await editor.UpdateEventAsync(eventId, input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateScheduleEventBody>("application/json")
            .WithName("update_schedule_event")
            .WithContract(ScheduleResponses.SetCurrentEvent);

        manage
            .MapGet(
                "/changes",
                async (
                    ScheduleChanges changes,
                    CancellationToken ct,
                    int limit = 20,
                    string? cursor = null
                ) => TypedResults.Ok(await changes.ListAsync(limit, cursor, ct))
            )
            .WithName("list_schedule_changes");

        manage
            .MapDelete(
                "/changes/{schedule_change_id}",
                async (
                    [FromRoute(Name = "schedule_change_id")] Guid changeId,
                    ScheduleEditor editor,
                    CancellationToken ct
                ) =>
                {
                    await editor.UndoAsync(changeId, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("undo_schedule_change")
            .WithContract(ScheduleResponses.UndoScheduleChange);
    }

    private static void MapSubscriptions(RouteGroupBuilder subscriptions)
    {
        subscriptions
            .MapGet("", async (Subscriptions service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(ct))
            )
            .WithName("list_subscriptions");

        subscriptions
            .MapPost("", async (HttpContext context, Subscriptions service, CancellationToken ct) =>
            {
                var input = await InputModelBinder.BindAndValidateAsync<CreateSubscriptionInput>(
                    context,
                    ct
                );
                var created = await service.CreateAsync(input, ct);
                return TypedResults.Created(
                    $"/api/schedule/subscriptions/{created.SubscriptionId}",
                    created
                );
            })
            .Accepts<CreateSubscriptionInput>("application/json")
            .WithName("create_subscription")
            .WithContract(ScheduleResponses.CreateSubscription);

        subscriptions
            .MapDelete(
                "/{subscription_id}",
                async (
                    [FromRoute(Name = "subscription_id")] Guid subscriptionId,
                    Subscriptions service,
                    CancellationToken ct
                ) =>
                {
                    await service.DeleteAsync(subscriptionId, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("delete_subscription")
            .WithContract(ScheduleResponses.UndoScheduleChange);
    }
}
