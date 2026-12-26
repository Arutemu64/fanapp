using System.Text.Json;
using FanFan.Api.Common;
using Microsoft.AspNetCore.Diagnostics;

namespace FanFan.Api.Middleware;

internal sealed class ApiExceptionHandler : IExceptionHandler
{
    public static bool ShouldSuppressDiagnostics(Exception exception) =>
        exception
            is InputValidationException
                or AppException { StatusCode: < StatusCodes.Status500InternalServerError }
                or BadHttpRequestException
                {
                    StatusCode: < StatusCodes.Status500InternalServerError
                };

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken
    )
    {
        switch (exception)
        {
            case InputValidationException validation:
                await ProblemResponseWriter.WriteValidationAsync(httpContext, validation.Errors);
                break;
            case AppException app:
                await ProblemResponseWriter.WriteAsync(
                    httpContext,
                    app.StatusCode,
                    app.Code,
                    app.Extensions
                );
                break;
            case BadHttpRequestException { StatusCode: StatusCodes.Status400BadRequest } badInput:
                var field = badInput.InnerException is JsonException jsonEx
                    ? jsonEx.Path ?? string.Empty
                    : string.Empty;
                await ProblemResponseWriter.WriteValidationAsync(
                    httpContext,
                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        [field] = ["Invalid request payload or parameter."],
                    }
                );
                break;
            case BadHttpRequestException badRequest:
                await ProblemResponseWriter.WriteAsync(
                    httpContext,
                    badRequest.StatusCode,
                    ErrorCodes.HttpError
                );
                break;
            default:
                await ProblemResponseWriter.WriteAsync(
                    httpContext,
                    StatusCodes.Status500InternalServerError,
                    ErrorCodes.InternalError
                );
                break;
        }

        return true;
    }
}
