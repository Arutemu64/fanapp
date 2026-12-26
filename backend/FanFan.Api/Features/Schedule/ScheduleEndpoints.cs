using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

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
            .WithSummary("Get festival schedule")
            .Produces<ScheduleResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .AddOpenApiOperationTransformer(
                (operation, _, _) =>
                {
                    AddCacheHeaders(operation.Responses?["200"]);
                    AddCacheHeaders(operation.Responses?["304"]);
                    return Task.CompletedTask;
                }
            );

        MapSetup(schedule.MapGroup("").RequireAuthorization(AuthorizationPolicies.ScheduleSetup));
        MapManagement(
            schedule.MapGroup("").RequireAuthorization(AuthorizationPolicies.ScheduleManage)
        );
        MapSubscriptions(schedule.MapGroup("/subscriptions").RequireAuthorization());
    }

    private static void AddCacheHeaders(IOpenApiResponse? response)
    {
        if (response is not OpenApiResponse result)
        {
            return;
        }

        result.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.OrdinalIgnoreCase);
        result.Headers["ETag"] = CacheHeader(
            "Send this value in If-None-Match on the next request."
        );
        result.Headers["Cache-Control"] = CacheHeader(
            "Revalidate the schedule before reuse (no-cache)."
        );
    }

    private static OpenApiHeader CacheHeader(string description) =>
        new()
        {
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        };

    private static async Task<IResult> GetScheduleAsync(
        HttpContext context,
        ScheduleCache cache,
        CancellationToken ct
    )
    {
        var snapshot = await cache.ReadAsync(ct);
        var etag = snapshot.ETag;
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.ETag = etag;
        foreach (var tag in context.Request.GetTypedHeaders().IfNoneMatch)
        {
            if (tag.Tag == "*" || tag.Tag == etag)
            {
                return TypedResults.StatusCode(StatusCodes.Status304NotModified);
            }
        }

        return TypedResults.Bytes(snapshot.Payload, "application/json");
    }

    private static void MapSetup(RouteGroupBuilder setup)
    {
        setup
            .MapPost(
                "/import",
                async (IFormFile file, ScheduleEditor editor, CancellationToken ct) =>
                {
                    var rows = await ScheduleSpreadsheet.ReadAsync(file, ct);
                    await editor.ImportAsync(rows, ct);
                    return TypedResults.NoContent();
                }
            )
            .DisableAntiforgery()
            .WithName("ImportSchedule")
            .WithSummary("Import schedule spreadsheet")
            .Produces<InvalidScheduleFileProblem>(
                StatusCodes.Status400BadRequest,
                ProblemResponseWriter.MediaType
            );

        setup
            .MapGet("/settings", async (ScheduleService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetSettingsAsync(ct))
            )
            .WithName("GetScheduleSettings")
            .WithSummary("Get stage schedule settings");

        setup
            .MapPatch(
                "/settings",
                async (
                    UpdateScheduleSettingsRequest input,
                    ScheduleService service,
                    CancellationToken ct
                ) =>
                {
                    await service.UpdateSettingsAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("UpdateScheduleSettings")
            .WithSummary("Update stage schedule settings");
    }

    private static void MapManagement(RouteGroupBuilder manage)
    {
        manage
            .MapPut(
                "/current",
                async (
                    SetCurrentScheduleEventRequest input,
                    ScheduleEditor editor,
                    CancellationToken ct
                ) =>
                {
                    await editor.SetCurrentAsync(input.EventId, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("SetCurrentEvent")
            .WithSummary("Set current stage event");

        manage
            .MapDelete("/current", async (ScheduleEditor editor, CancellationToken ct) =>
            {
                await editor.SetCurrentAsync(null, ct);
                return TypedResults.NoContent();
            })
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("ClearCurrentEvent")
            .WithSummary("Clear current stage event");

        manage
            .MapPatch(
                "/{eventId}",
                async (
                    Guid eventId,
                    UpdateScheduleEventRequest input,
                    ScheduleEditor editor,
                    CancellationToken ct
                ) =>
                {
                    await editor.UpdateEventAsync(eventId, input, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("UpdateScheduleEvent")
            .WithSummary("Skip, restore or move a schedule event");

        manage
            .MapGet(
                "/changes",
                async (
                    ScheduleChanges changes,
                    CancellationToken ct,
                    [Range(1, 100)] int limit = 20,
                    [MaxLength(200)] string? cursor = null
                ) => TypedResults.Ok(await changes.ListAsync(limit, cursor, ct))
            )
            .WithName("ListScheduleChanges")
            .WithSummary("List stage schedule changes");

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
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UndoScheduleChange")
            .WithSummary("Undo a schedule change");
    }

    private static void MapSubscriptions(RouteGroupBuilder subscriptions)
    {
        subscriptions
            .MapGet("", async (Subscriptions service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(ct))
            )
            .WithName("ListSubscriptions")
            .WithSummary("List my event reminder subscriptions");

        subscriptions
            .MapPost(
                "",
                async (
                    CreateSubscriptionRequest input,
                    Subscriptions service,
                    CancellationToken ct
                ) =>
                {
                    var created = await service.CreateAsync(input, ct);
                    return TypedResults.Created(
                        $"/api/schedule/subscriptions/{created.SubscriptionId}",
                        created
                    );
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateSubscription")
            .WithSummary("Subscribe to event reminders");

        subscriptions
            .MapDelete(
                "/{subscriptionId}",
                async (Guid subscriptionId, Subscriptions service, CancellationToken ct) =>
                {
                    await service.DeleteAsync(subscriptionId, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteSubscription")
            .WithSummary("Remove an event reminder subscription");
    }
}
