using FanFan.Api.Common;
using Microsoft.AspNetCore.Diagnostics;

namespace FanFan.Api.Middleware;

internal sealed partial class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger)
    : IExceptionHandler
{
    [LoggerMessage(3, LogLevel.Error, "Unhandled exception while handling request")]
    private static partial void Unhandled(ILogger logger, Exception exception);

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
            case AppException { StatusCode: not StatusCodes.Status500InternalServerError } app:
                await ProblemResponseWriter.WriteAsync(
                    httpContext,
                    app.StatusCode,
                    app.Code,
                    app.Extensions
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
                Unhandled(logger, exception);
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
