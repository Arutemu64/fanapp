using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Bootstrap;

internal static class SpaHosting
{
    public static void UseBundledSpa(this WebApplication app)
    {
        // The API-only development target runs behind Vite, which strips /api itself.
        var root = app.Environment.ContentRootPath;
        if (!File.Exists(Path.Combine(root, "200.html")))
        {
            return;
        }

        var options = app.Services.GetRequiredService<IOptions<FanFanOptions>>().Value;
        var shell = RenderShell(File.ReadAllText(Path.Combine(root, "200.html")), options);
        var revision = Convert.ToHexString(SHA256.HashData(shell));
        var worker = Encoding.UTF8.GetBytes(
            File.ReadAllText(Path.Combine(root, "service-worker.js"))
                .Replace("__FANFAN_SHELL__", revision, StringComparison.Ordinal)
        );

        app.MapWhen(
            context =>
                !context.Request.Path.StartsWithSegments(
                    "/api",
                    StringComparison.OrdinalIgnoreCase
                ),
            spa =>
            {
                spa.UseStaticFiles(
                    new StaticFileOptions
                    {
                        OnPrepareResponse = file =>
                        {
                            file.Context.Response.Headers.CacheControl =
                                file.Context.Request.Path.StartsWithSegments(
                                    "/_app/immutable",
                                    StringComparison.OrdinalIgnoreCase
                                )
                                    ? "public, max-age=31536000, immutable"
                                    : "no-cache";
                        },
                    }
                );
                spa.Run(context => ServeAsync(context, shell, worker));
            }
        );
        app.UsePathBase("/api");
        app.UseRouting();
    }

    internal static byte[] RenderShell(string template, FanFanOptions options)
    {
        var siteUrl = new Uri(options.Web.PublicUrl).GetLeftPart(UriPartial.Authority);
        var sentry = options.Client.Sentry;
        var umami = options.Client.Umami;
        var settings = JsonSerializer.Serialize(
            new
            {
                siteUrl,
                sentry = new
                {
                    sentry.Dsn,
                    sentry.Environment,
                    sentry.TracesSampleRate,
                },
                umami = new { umami.ScriptUrl, umami.WebsiteId },
            },
            JsonSerializerOptions.Web
        );
        return Encoding.UTF8.GetBytes(
            template
                .Replace(
                    "__FANFAN_ORIGIN__",
                    HtmlEncoder.Default.Encode(siteUrl),
                    StringComparison.Ordinal
                )
                .Replace(
                    "__FANFAN_CLIENT__",
                    HtmlEncoder.Default.Encode(settings),
                    StringComparison.Ordinal
                )
        );
    }

    private static Task ServeAsync(HttpContext context, byte[] shell, byte[] worker)
    {
        var request = context.Request;
        var path = request.Path;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = "GET, HEAD";
            return Task.CompletedTask;
        }

        if (path == "/healthz")
        {
            return Results.Text("ok\n").ExecuteAsync(context);
        }

        var isWorker = path == "/service-worker.js";
        if (
            !isWorker
            && path != "/200.html"
            && (
                path.StartsWithSegments("/_app", StringComparison.OrdinalIgnoreCase)
                || Path.HasExtension(path.Value)
            )
        )
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        context.Response.Headers.CacheControl = isWorker
            ? "no-cache, no-store, must-revalidate"
            : "no-cache";
        context.Response.ContentType = isWorker
            ? "text/javascript; charset=utf-8"
            : "text/html; charset=utf-8";
        var body = isWorker ? worker : shell;
        context.Response.ContentLength = body.Length;
        return HttpMethods.IsHead(request.Method)
            ? Task.CompletedTask
            : context.Response.Body.WriteAsync(body, context.RequestAborted).AsTask();
    }
}
