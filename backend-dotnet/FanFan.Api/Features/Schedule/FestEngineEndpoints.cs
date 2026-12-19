using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Schedule;

public static class FestEngineEndpoints
{
    public static IEndpointRouteBuilder MapFestEngineEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints
            .MapPost("/webhooks/festengine", ProcessEventAsync)
            .Accepts<FestEngineEvent>("application/json")
            .Produces<FestEngineWebhookResponse>(StatusCodes.Status200OK)
            .WithTags("Webhooks")
            .AllowAnonymous()
            .WithName("process_festengine_event")
            .WithContract(FestEngineResponses.ProcessEvent)
            .WithSummary("Process FestEngine webhook")
            .WithDescription(
                "Applies stage events from the FestEngine playback console: the current act, skips and moves. Signed per Standard Webhooks."
            );

        return endpoints;
    }

    private static async Task<IResult> ProcessEventAsync(
        HttpContext httpContext,
        IOptions<FanFanOptions> options,
        ScheduleEditor editor,
        TimeProvider clock,
        ILoggerFactory loggerFactory,
        [FromHeader(Name = "webhook-id")] string? webhookId = null,
        [FromHeader(Name = "webhook-timestamp")] string? webhookTimestamp = null,
        [FromHeader(Name = "webhook-signature")] string? webhookSignature = null,
        CancellationToken ct = default
    )
    {
        using var buffer = new MemoryStream();
        await httpContext.Request.Body.CopyToAsync(buffer, ct);
        var rawBody = buffer.ToArray();

        var now = clock.GetUtcNow();
        var secret = options.Value.FestEngine.WebhookSecret;
        if (
            !FestEngineSignature.Verify(
                secret,
                webhookId,
                webhookTimestamp,
                webhookSignature,
                rawBody,
                now
            )
        )
        {
            return TypedResults.StatusCode(StatusCodes.Status404NotFound);
        }

        var evt = DeserializeEvent(rawBody);
        if (evt.IsStale(now))
        {
            return TypedResults.Ok(new FestEngineWebhookResponse(FestEngineWebhookStatus.Stale));
        }

        var action = FestEngineEvents.ToActionInput(evt);
        if (action is null)
        {
            return TypedResults.Ok(new FestEngineWebhookResponse(FestEngineWebhookStatus.Ignored));
        }

        var logger = loggerFactory.CreateLogger("FanFan.FestEngine");
        var changed = await editor.ApplyStageConsoleActionAsync(action, logger, ct);
        var status = changed ? FestEngineWebhookStatus.Updated : FestEngineWebhookStatus.Unchanged;
        return TypedResults.Ok(new FestEngineWebhookResponse(status));
    }

    private static FestEngineEvent DeserializeEvent(byte[] rawBody)
    {
        try
        {
            var evt = JsonSerializer.Deserialize<FestEngineEvent>(
                rawBody,
                FanFanJson.DefaultOptions
            );
            if (evt is null || string.IsNullOrEmpty(evt.Type) || evt.Data is null)
            {
                throw new InputValidationException([
                    new ValidationErrorDetail(
                        ["body"],
                        "value_error",
                        new Dictionary<string, object>(StringComparer.Ordinal)
                    ),
                ]);
            }

            return evt;
        }
        catch (JsonException)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["body"],
                    "json_invalid",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }
    }
}
