using FanFan.Api.Common;

namespace FanFan.Api.Features.Feedback;

public static class FeedbackEndpoints
{
    public static IEndpointRouteBuilder MapFeedbackEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var feedback = endpoints.MapGroup("/feedback").WithTags("Feedback").RequireAuthorization();

        feedback
            .MapPost(
                "",
                async (HttpContext httpContext, FeedbackService service, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<SubmitFeedbackInput>(
                        httpContext,
                        ct
                    );
                    var output = await service.SubmitAsync(input, ct);
                    return TypedResults.Json(output, statusCode: StatusCodes.Status201Created);
                }
            )
            .Accepts<SubmitFeedbackInput>("application/json")
            .Produces<SubmitFeedbackOutput>(StatusCodes.Status201Created)
            .WithName("submit_feedback")
            .WithContract(FeedbackResponses.SubmitFeedback)
            .WithSummary("Submit app feedback")
            .WithDescription("Submits free-text feedback about the app from the current user.");

        feedback
            .MapGet(
                "",
                async (
                    FeedbackService service,
                    CancellationToken ct,
                    int limit = 20,
                    string? cursor = null
                ) => TypedResults.Ok(await service.ListAsync(limit, cursor, ct))
            )
            .RequireAuthorization(AuthorizationPolicies.FeedbackRead)
            .WithName("list_feedback")
            .WithSummary("List app feedback")
            .WithDescription(
                "Returns a paginated list of feedback submitted by users, newest first. Requires the feedback:read permission."
            );

        return endpoints;
    }
}
