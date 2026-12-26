using FanFan.Api.Bootstrap;
using FanFan.Api.Cli;
using FanFan.Api.Common;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Debug;
using FanFan.Api.Features.Feedback;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Quest;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Settings;
using FanFan.Api.Features.Sync;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Features.Users;
using FanFan.Api.Features.Voting;
using JasperFx;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);
if (OperatorCli.IsStandaloneCommand(args))
{
    Environment.ExitCode = OperatorCli.RunStandalone(
        builder.Configuration,
        builder.Environment,
        args
    );
    return;
}

builder.WebHost.UseSentry(WebhookLogRedaction.ConfigureSentry);
builder.Logging.UseRedactedLoggerScopes();

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxRequestBodySize = RequestSizeLimitMiddleware.MaxBodySizeBytes;
});

builder.Services.AddFanFanOptions(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddFanFanPersistence();
builder.Services.AddFanFanWeb();
builder.Services.AddFanFanIntegrations();
builder.Services.AddFanFanFeatures();
builder.Services.AddFanFanAuthentication();

builder.Services.AddFanFanOpenApi();
builder.Services.AddFanFanJobs(builder.Configuration);
var app = builder.Build();
if (OperatorCli.IsCliInvocation(args))
{
    Environment.ExitCode = await OperatorCli.RunAsync(app.Services, args);
    return;
}

app.UseFanFanHttpPipeline();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapGet(
        "/events",
        (HttpContext context, LiveEventStreams events, IHostApplicationLifetime lifetime) =>
            events.Stream(context, lifetime)
    )
    .WithName("StreamEvents")
    .WithSummary("Stream live updates")
    .WithTags("SSE")
    .AllowAnonymous()
    .AddOpenApiOperationTransformer(
        async (operation, context, ct) =>
        {
            var eventNameSchema = await context.GetOrCreateSchemaAsync(
                typeof(SseEventName),
                cancellationToken: ct
            );
            context.Document?.AddComponent("SseEventName", eventNameSchema);
            var itemSchema = await context.GetOrCreateSchemaAsync(
                typeof(SseStreamItem),
                cancellationToken: ct
            );
            if (itemSchema is OpenApiSchema { Properties: { } props })
            {
                props["event"] = new OpenApiSchemaReference("SseEventName", context.Document);
            }

            operation.Responses ??= new OpenApiResponses();
            operation.Responses["200"] = new OpenApiResponse
            {
                Description = "SSE stream established.",
                Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                {
                    ["text/event-stream"] = new OpenApiMediaType { ItemSchema = itemSchema },
                },
            };
        }
    );
app.MapDebugEndpoints();
app.MapSettingsEndpoints();
app.MapScheduleEndpoints();
app.MapAuthEndpoints();
var me = app.MapGroup("/me").WithTags("Current user").RequireAuthorization();
me.MapCurrentUserEndpoints();
me.MapCredentialEndpoints();
app.MapTicketEndpoints();
app.MapUserAdminEndpoints();
app.MapSyncEndpoints();
app.MapVotingEndpoints();
app.MapQuestEndpoints();
app.MapNotificationEndpoints();
app.MapFeedbackEndpoints();
app.MapFestEngineEndpoints();

if (args is ["export-openapi", var output])
{
    await app.ExportOpenApiAsync(output);
    return;
}

if (args.Length > 0 && args[0] is "codegen" or "describe")
{
    Environment.ExitCode = await app.RunJasperFxCommands(args);
    return;
}

await app.RunAsync();

public partial class Program;
