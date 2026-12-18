using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Tickets;

public static class TicketEndpoints
{
    public static IEndpointRouteBuilder MapTicketEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints
            .MapPost(
                "/me/ticket",
                async (HttpContext httpContext, TicketService service, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<LinkTicketInput>(
                        httpContext,
                        ct
                    );
                    await service.LinkAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<LinkTicketInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithTags("Current user")
            .RequireAuthorization()
            .WithName("link_ticket")
            .WithContract(TicketsResponses.LinkTicket)
            .WithSummary("Link ticket")
            .WithDescription("Links provided ticket to current user.");

        var tickets = endpoints
            .MapGroup("/tickets")
            .WithTags("Tickets")
            .RequireAuthorization(AuthorizationPolicies.TicketsManage);

        tickets
            .MapGet(
                "",
                async (
                    TicketService service,
                    CancellationToken ct,
                    int limit = 20,
                    string? cursor = null,
                    string? q = null
                ) => TypedResults.Ok(await service.ListAsync(limit, cursor, q, ct))
            )
            .WithName("list_tickets")
            .WithSummary("List tickets")
            .WithDescription(
                "Newest-first list of every ticket, generated or imported from TicketsCloud, with the user who linked it."
            );

        tickets
            .MapGet("/tcloud-event-roles", async (TicketService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetTCloudEventRolesAsync(ct))
            )
            .WithName("get_tcloud_event_roles")
            .WithSummary("Get TicketsCloud event roles")
            .WithDescription(
                "Returns which role a ticket bought for each TicketsCloud event grants, and whether TicketsCloud is configured."
            );

        tickets
            .MapPut(
                "/tcloud-event-roles",
                async (HttpContext httpContext, TicketService service, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<SetTCloudEventRolesInput>(
                            httpContext,
                            ct
                        );
                    await service.SetTCloudEventRolesAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<SetTCloudEventRolesInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("set_tcloud_event_roles")
            .WithSummary("Replace TicketsCloud event roles")
            .WithDescription("Replaces the whole event-to-role mapping for future ticket imports.");

        endpoints
            .MapPost(
                "/ticket-batches",
                async (HttpContext httpContext, TicketService service, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<GenerateTicketsInput>(
                        httpContext,
                        ct
                    );
                    var result = await service.GenerateBatchAsync(input, ct);
                    return TypedResults.Json(result, statusCode: StatusCodes.Status201Created);
                }
            )
            .Accepts<GenerateTicketsInput>("application/json")
            .Produces<GenerateTicketsOutput>(StatusCodes.Status201Created)
            .WithTags("Tickets")
            .RequireAuthorization(AuthorizationPolicies.TicketsManage)
            .WithName("create_ticket_batch")
            .WithContract(TicketsResponses.CreateTicketBatch)
            .WithSummary("Generate a batch of tickets")
            .WithDescription(
                "Generates a batch of new tickets for the given role. Repeating the same batch_id returns the existing barcodes."
            );

        endpoints
            .MapPost("/webhooks/tcloud/{token}", ProcessTCloudOrderAsync)
            .Accepts<TCloudWebhookPayload>("application/json")
            .Produces<TCloudWebhookResponse>(StatusCodes.Status200OK)
            .WithTags("Webhooks")
            .AllowAnonymous()
            .WithName("process_tcloud_order")
            .WithContract(TicketsResponses.ProcessTcloudOrder)
            .WithSummary("Process TicketsCloud webhook")
            .WithDescription("Handles incoming webhook events from TicketsCloud ticketing system.");

        return endpoints;
    }

    private static async Task<IResult> ProcessTCloudOrderAsync(
        string token,
        HttpContext httpContext,
        IOptions<FanFanOptions> options,
        TicketImportService importer,
        CancellationToken ct
    )
    {
        var expected = options.Value.Tcloud.WebhookSecret;
        if (!IsWebhookTokenValid(token, expected))
        {
            return TypedResults.StatusCode(StatusCodes.Status404NotFound);
        }

        TCloudWebhookPayload? payload;
        try
        {
            payload = await JsonSerializer.DeserializeAsync<TCloudWebhookPayload>(
                httpContext.Request.Body,
                FanFanJson.DefaultOptions,
                ct
            );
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

        if (payload?.Data?.Id is null)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["body", "data", "id"],
                    "missing",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        var count = await importer.ProcessOrderAsync(payload.Data.Id, ct);
        return TypedResults.Ok(new TCloudWebhookResponse(count));
    }

    private static bool IsWebhookTokenValid(string incoming, string? expected)
    {
        if (string.IsNullOrEmpty(expected))
        {
            return false;
        }

        // Hash both sides so FixedTimeEquals does not leak secret length.
        var incomingHash = SHA256.HashData(Encoding.UTF8.GetBytes(incoming));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(incomingHash, expectedHash);
    }
}
