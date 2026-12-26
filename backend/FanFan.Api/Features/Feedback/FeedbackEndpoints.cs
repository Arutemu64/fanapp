using System.ComponentModel.DataAnnotations;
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
                async (
                    SubmitFeedbackRequest input,
                    FeedbackService service,
                    CancellationToken ct
                ) =>
                {
                    var output = await service.SubmitAsync(input, ct);
                    return TypedResults.Created($"/feedback/{output.FeedbackId}", output);
                }
            )
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SubmitFeedback")
            .WithSummary("Submit app feedback")
            .WithDescription("Submits free-text feedback about the app from the current user.");

        feedback
            .MapGet(
                "",
                async (
                    FeedbackService service,
                    CancellationToken ct,
                    [Range(1, 100)] int limit = 20,
                    [MaxLength(200)] string? cursor = null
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
