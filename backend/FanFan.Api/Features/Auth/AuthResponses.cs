using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Auth;

internal static class AuthResponses
{
    internal static void Login(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "401",
            ProblemRefResponse("Invalid email or password.", "ProblemDetails", doc)
        );
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }

    internal static void GetCaptchaChallenge(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }

    internal static void RequestLoginCode(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "403",
            ProblemRefResponse("Captcha verification failed.", "ProblemDetails", doc)
        );
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
        responses.TryAdd(
            "502",
            ProblemRefResponse("The email could not be delivered.", "ProblemDetails", doc)
        );
    }

    internal static void LoginWithCode(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "400",
            ProblemRefResponse("Code is invalid or expired.", "ProblemDetails", doc)
        );
        responses.TryAdd("404", ProblemRefResponse("User not found.", "ProblemDetails", doc));
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }

    internal static void StartSocialLogin(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "303",
            new OpenApiResponse { Description = "Redirect on provider error." }
        );
    }

    internal static void ChangeCurrentUserPassword(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
        responses.TryAdd(
            "400",
            ProblemRefResponse(
                "Incorrect password, missing email or weak new password.",
                "ProblemDetails",
                doc
            )
        );
        responses.TryAdd("404", ProblemRefResponse("User not found.", "ProblemDetails", doc));
    }

    internal static void ChangeCurrentUserEmail(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("User not found.", "ProblemDetails", doc));
        responses.TryAdd(
            "409",
            ProblemRefResponse("Email already in use by another account.", "ProblemDetails", doc)
        );
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }

    internal static Task TransformSchemaAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;
        if (clrType == typeof(CaptchaChallengeResponse) && schema.Properties is not null)
        {
            schema.Properties["challenge"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object | JsonSchemaType.Null,
                AdditionalPropertiesAllowed = true,
            };
        }
        return Task.CompletedTask;
    }
}
