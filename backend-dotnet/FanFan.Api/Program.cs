using System.Net;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Debug;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Settings;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Wolverine;
using Wolverine.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxRequestBodySize = RequestSizeLimitMiddleware.MaxBodySizeBytes;
});

builder.Services.ConfigureHttpJsonOptions(options => FanFanJson.Configure(options.SerializerOptions));

builder.Services.AddFanFanOptions(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton(sp => Npgsql.NpgsqlDataSource.Create(
    sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.BuildConnectionString()));
builder.Services.AddDbContextWithWolverineIntegration<FanFanDbContext>((sp, options) =>
{
    options.UseNpgsql(sp.GetRequiredService<Npgsql.NpgsqlDataSource>());
}, BackgroundJobs.Schema);

builder.Services.AddSingleton(sp =>
{
    var options = sp.GetRequiredService<IOptions<FanFanOptions>>().Value;
    var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("FanFan.Deployment");
    var baseDirectory = sp.GetRequiredService<IHostEnvironment>().ContentRootPath;
    return PublicDeploymentBuilder.Build(options, baseDirectory, logger);
});

builder.Services.AddDataProtection();
builder.Services.AddSingleton<PostgresDataProtectionXmlRepository>();
builder.Services.AddOptions<KeyManagementOptions>()
    .Configure<PostgresDataProtectionXmlRepository>((options, repository) =>
    {
        options.XmlRepository = repository;
    });

builder.Services.AddOptions<ForwardedHeadersOptions>()
    .Configure<IOptions<FanFanOptions>>((forwarded, fanFanOptions) =>
    {
        forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        forwarded.ForwardLimit = 1;
        foreach (var rawProxy in fanFanOptions.Value.Web.TrustedProxies.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            var trimmed = rawProxy.Trim();
            if (IPAddress.TryParse(trimmed, out var ip))
            {
                forwarded.KnownProxies.Add(ip);
            }
            else if (System.Net.IPNetwork.TryParse(trimmed, out var network))
            {
                forwarded.KnownIPNetworks.Add(network);
            }
        }
    });

builder.Services.AddSingleton<Argon2idHasher>();
builder.Services.AddSingleton<ExpiringStateStore>();
builder.Services.AddSingleton<ICodeDelivery, CodeDelivery>();
builder.Services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
    new ConfigurationManager<OpenIdConnectConfiguration>(
        "https://oauth.telegram.org/.well-known/openid-configuration",
        new OpenIdConnectConfigurationRetriever()));
builder.Services.AddHttpClient<ISocialProviders, SocialProviders>()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
    });

builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<ScheduleService>();
builder.Services.AddScoped<ScheduleEditor>();
builder.Services.AddScoped<ScheduleChanges>();
builder.Services.AddScoped<Subscriptions>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<CurrentUserProvider>();
builder.Services.AddScoped<CaptchaService>();
builder.Services.AddScoped<PasswordAuthService>();
builder.Services.AddScoped<EmailCodeService>();
builder.Services.AddScoped<SocialAuthService>();
builder.Services.AddScoped<CurrentUserService>();

builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>()
    .Configure<IOptions<FanFanOptions>>((cors, fanFanOptions) =>
    {
        var origins = fanFanOptions.Value.Web.GetCorsOrigins().ToArray();
        cors.AddDefaultPolicy(policy =>
        {
            policy.WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        });
    });

builder.Services
    .AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
        SessionAuthenticationHandler.SchemeName,
        _ => { });

builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemAuthorizationResultHandler>();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AuthorizationPolicies.ScheduleSetup, policy => policy.RequireAssertion(ctx =>
        ProblemAuthorizationResultHandler.HasPermission(ctx.User, Permissions.ScheduleSetup)))
    .AddPolicy(AuthorizationPolicies.ScheduleManage, policy => policy.RequireAssertion(ctx =>
        ProblemAuthorizationResultHandler.HasPermission(ctx.User, Permissions.ScheduleManage)))
    .AddPolicy(
        AuthorizationPolicies.SettingsManage,
        policy => policy.RequireAssertion(ctx =>
            ProblemAuthorizationResultHandler.HasPermission(ctx.User, Permissions.SettingsManage)));

builder.Services.AddFanFanOpenApi();
builder.Services.AddHostedService<DatabaseInitializer>();
builder.Services.AddSingleton<LiveEvents>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<LiveEvents>());
builder.Services.AddWolverine(BackgroundJobs.Configure);

var app = builder.Build();
if (OperatorCli.IsCliInvocation(args))
{
    Environment.ExitCode = await OperatorCli.RunAsync(app.Services, args);
    return;
}

app.UseForwardedHeaders();
app.UseMiddleware<RequestContextMiddleware>();
app.UseMiddleware<ResponseHardeningMiddleware>();
app.UseCors();
app.UseMiddleware<RequestSizeLimitMiddleware>();
app.UseMiddleware<ProblemExceptionMiddleware>();
app.UseStatusCodePages(async statusContext =>
{
    var httpContext = statusContext.HttpContext;
    if (httpContext.Response.HasStarted)
    {
        return;
    }

    await ProblemResponseWriter.WriteAsync(
        httpContext,
        httpContext.Response.StatusCode,
        ErrorCodes.HttpError,
        cancellationToken: httpContext.RequestAborted);
});

app.Use(async (context, next) =>
{
    var request = context.Request;
    if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) &&
        request.Headers.Origin is { Count: > 0 } origin)
    {
        var web = context.RequestServices.GetRequiredService<IOptions<FanFanOptions>>().Value.Web;
        if (!web.GetCorsOrigins().Contains(origin.ToString(), StringComparer.OrdinalIgnoreCase))
        {
            throw new AccessDeniedException();
        }
    }

    await next(context);
});

app.UseAuthentication();
app.UseMiddleware<ExpectedUserIdMiddleware>();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
}

app.MapGet("/events", (HttpContext context, LiveEvents events, IHostApplicationLifetime lifetime) =>
    events.StreamAsync(context, lifetime))
    .WithName("stream_events")
    .WithTags("SSE")
    .Produces(200, contentType: "text/event-stream")
    .AllowAnonymous();
app.MapDebugEndpoints();
app.MapSettingsEndpoints();
app.MapScheduleEndpoints();
app.MapAuthEndpoints();
app.MapCurrentUserEndpoints();

await app.RunAsync();

public partial class Program;
