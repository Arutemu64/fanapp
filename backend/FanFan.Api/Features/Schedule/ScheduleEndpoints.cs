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
            .WithName("GetSchedule")
            .WithContract(ScheduleResponses.GetSchedule)
            .Produces<ScheduleResponse>()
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
            .Accepts<ImportScheduleRequest>("multipart/form-data")
            .WithName("ImportSchedule")
            .Produces<InvalidScheduleFileProblem>(400, ProblemResponseWriter.MediaType);

        setup
            .MapGet("/settings", async (ScheduleService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetSettingsAsync(ct))
            )
            .WithName("GetScheduleSettings");

        setup
            .MapPatch(
                "/settings",
                async (HttpContext context, ScheduleService service, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateScheduleSettingsRequest>(
                            context,
                            ct
                        );
                    await service.UpdateSettingsAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateScheduleSettingsRequest>("application/json")
            .WithName("UpdateScheduleSettings");
    }

    private static void MapManagement(RouteGroupBuilder manage)
    {
        manage
            .MapPut(
                "/current",
                async (HttpContext context, ScheduleEditor editor, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<SetCurrentScheduleEventRequest>(
                            context,
                            ct
                        );
                    await editor.SetCurrentAsync(input.EventId, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<SetCurrentScheduleEventRequest>("application/json")
            .WithName("SetCurrentEvent")
            .WithContract(ScheduleResponses.SetCurrentEvent);

        manage
            .MapDelete("/current", async (ScheduleEditor editor, CancellationToken ct) =>
            {
                await editor.SetCurrentAsync(null, ct);
                return TypedResults.NoContent();
            })
            .WithName("ClearCurrentEvent")
            .WithContract(ScheduleResponses.ClearCurrentEvent);

        manage
            .MapPatch(
                "/{eventId}",
                async (
                    Guid eventId,
                    HttpContext context,
                    ScheduleEditor editor,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateScheduleEventRequest>(
                            context,
                            ct
                        );
                    await editor.UpdateEventAsync(eventId, input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateScheduleEventRequest>("application/json")
            .WithName("UpdateScheduleEvent")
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
            .WithName("ListScheduleChanges");

        manage
            .MapDelete(
                "/changes/{scheduleChangeId}",
                async (
                    [FromRoute(Name = "scheduleChangeId")] Guid changeId,
                    ScheduleEditor editor,
                    CancellationToken ct
                ) =>
                {
                    await editor.UndoAsync(changeId, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("UndoScheduleChange")
            .WithContract(ScheduleResponses.UndoScheduleChange);
    }

    private static void MapSubscriptions(RouteGroupBuilder subscriptions)
    {
        subscriptions
            .MapGet("", async (Subscriptions service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(ct))
            )
            .WithName("ListSubscriptions");

        subscriptions
            .MapPost("", async (HttpContext context, Subscriptions service, CancellationToken ct) =>
            {
                var input = await InputModelBinder.BindAndValidateAsync<CreateSubscriptionRequest>(
                    context,
                    ct
                );
                var created = await service.CreateAsync(input, ct);
                return TypedResults.Created(
                    $"/api/schedule/subscriptions/{created.SubscriptionId}",
                    created
                );
            })
            .Accepts<CreateSubscriptionRequest>("application/json")
            .WithName("CreateSubscription")
            .WithContract(ScheduleResponses.CreateSubscription);

        subscriptions
            .MapDelete(
                "/{subscriptionId}",
                async (Guid subscriptionId, Subscriptions service, CancellationToken ct) =>
                {
                    await service.DeleteAsync(subscriptionId, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("DeleteSubscription")
            .WithContract(ScheduleResponses.UndoScheduleChange);
    }
}
