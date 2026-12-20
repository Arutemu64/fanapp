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
                    var input = await InputModelBinder.BindAndValidateAsync<SubmitFeedbackRequest>(
                        httpContext,
                        ct
                    );
                    var output = await service.SubmitAsync(input, ct);
                    return TypedResults.Created($"/feedback/{output.FeedbackId}", output);
                }
            )
            .Accepts<SubmitFeedbackRequest>("application/json")
            .Produces<SubmitFeedbackResponse>(StatusCodes.Status201Created)
            .WithName("SubmitFeedback")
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
            .WithName("ListFeedback")
            .WithSummary("List app feedback")
            .WithDescription(
                "Returns a paginated list of feedback submitted by users, newest first. Requires the feedback:read permission."
            );

        return endpoints;
    }
}
