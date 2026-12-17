using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using System.Threading.RateLimiting;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Debug;
using FanFan.Api.Features.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxRequestBodySize = RequestSizeLimitMiddleware.MaxBodySizeBytes;
});

builder.Services.AddOptions<DatabaseOptions>()
    .BindConfiguration("Database")
    .Validate(db => !string.IsNullOrWhiteSpace(db.Password), "Database:Password is required.")
    .Validate(db => !string.IsNullOrWhiteSpace(db.Name), "Database:Name is required.")
    .Validate(db => db.Port is >= 1 and <= 65535, "Invalid Database:Port.")
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<FanFanOptions>, FanFanOptionsValidator>();
builder.Services
    .AddOptions<FanFanOptions>()
    .Bind(builder.Configuration)
    .ValidateOnStart();

builder.Services.ConfigureHttpJsonOptions(httpJson =>
{
    FanFanJson.Configure(httpJson.SerializerOptions, disallowUnmapped: false);
});

builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<FanFanDbContext>((sp, dbOptions) =>
{
    var database = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
    dbOptions.UseNpgsql(database.BuildConnectionString());
});

builder.Services.AddSingleton(sp =>
{
    var options = sp.GetRequiredService<IOptions<FanFanOptions>>().Value;
    var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("FanFan.Deployment");
    var baseDirectory = sp.GetRequiredService<IHostEnvironment>().ContentRootPath;
    return PublicDeploymentBuilder.Build(options, baseDirectory, logger);
});

builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<Sessions>();
builder.Services.AddScoped<CurrentUserProvider>();
builder.Services.AddScoped<Passwords>();
builder.Services.AddDataProtection();
builder.Services.AddScoped<Captcha>();
builder.Services.AddScoped<SocialLogin>();
builder.Services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
    new ConfigurationManager<OpenIdConnectConfiguration>("https://oauth.telegram.org/.well-known/openid-configuration",
        new OpenIdConnectConfigurationRetriever()));
builder.Services.AddHttpClient<ISocialProviders, SocialProviders>()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddScoped<EmailCodes>();
builder.Services.AddSingleton<ICodeDelivery, CodeDelivery>();
builder.Services.AddSingleton<PasswordHasher<Account>>();
builder.Services.AddRateLimiter(options =>
{
    options.OnRejected = (context, _) => throw new RateLimitedException(context.HttpContext.Request.Path.Value switch
    {
        "/auth/request-login-code" or "/me/email" => "TOO_MANY_LOGIN_CODE_REQUESTS",
        "/auth/login-with-code" or "/auth/confirm-email-code" => "TOO_MANY_OTP_ATTEMPTS",
        _ => "TOO_MANY_LOGIN_ATTEMPTS"
    }, 600);
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        $"{context.Connection.RemoteIpAddress}:{context.Request.Path}",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = context.Request.Path == "/auth/captcha-challenge" ? 60 : 20,
            Window = TimeSpan.FromMinutes(10)
        }));
});

builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>()
    .Configure<IOptions<FanFanOptions>>((cors, options) =>
    {
        var origins = options.Value.Web.GetCorsOrigins().ToArray();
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
    .AddPolicy(AuthorizationPolicies.SettingsManage, policy =>
        policy.RequireAssertion(ctx =>
            ProblemAuthorizationResultHandler.HasPermission(ctx.User, Permissions.SettingsManage)));

builder.Services.AddFanFanOpenApi();

builder.Services.AddHostedService<DatabaseInitializer>();

var app = builder.Build();
if (args is ["users", "create", var username, var email, "--role", var role])
{
    await Passwords.BootstrapAsync(app.Services, username, email, role);
    return;
}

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
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        context.Request.Headers.TryGetValue("X-Expected-User-Id", out var expected) &&
        (!Guid.TryParse(expected, out var id) || context.User.FindFirstValue(ClaimTypes.NameIdentifier) != id.ToString()))
    {
        throw new AccessDeniedException();
    }

    await next(context);
});
app.UseRateLimiter();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
}

app.MapDebugEndpoints();
app.MapSettingsEndpoints();
app.MapAccounts();
EmailCodes.Map(app);
SocialLogin.Map(app);

await app.RunAsync();

public partial class Program;
