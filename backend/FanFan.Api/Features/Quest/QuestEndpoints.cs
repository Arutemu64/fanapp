using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Quest;

public static class QuestEndpoints
{
    public static RouteGroupBuilder MapQuestEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/quest").WithTags("Quest").RequireAuthorization();

        group
            .MapGet("", async (QuestService quest, CancellationToken ct) =>
                TypedResults.Ok(await quest.GetQuestAsync(ct))
            )
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("GetQuest")
            .WithSummary("Get the quest");

        group
            .MapGet(
                "/history",
                async (
                    QuestService quest,
                    [Range(1, 100)] int limit = 20,
                    [MaxLength(200)] string? cursor = null,
                    CancellationToken ct = default
                ) => TypedResults.Ok(await quest.ListHistoryAsync(limit, cursor, ct))
            )
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ListQuestHistory")
            .WithSummary("List my quest awards");

        group
            .MapGet(
                "/players",
                async (
                    [Required, MinLength(1), MaxLength(64)] string q,
                    QuestService quest,
                    CancellationToken ct
                ) => TypedResults.Ok(await quest.FindPlayersAsync(q, ct))
            )
            .WithName("FindQuestPlayers")
            .WithSummary("Find quest players")
            .RequireAuthorization(AuthorizationPolicies.QuestAward);

        group
            .MapGet(
                "/players/{number:int}",
                async (
                    [Range(UserEntity.MinGeneratedNumber, UserEntity.MaxGeneratedNumber)]
                        int number,
                    QuestService quest,
                    CancellationToken ct
                ) => TypedResults.Ok(await quest.GetPlayerAsync(number, ct))
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetQuestPlayer")
            .WithSummary("Get a quest player")
            .RequireAuthorization(AuthorizationPolicies.QuestAward);

        group
            .MapPost(
                "/awards",
                async (AwardQuestPointsRequest input, QuestService quest, CancellationToken ct) =>
                {
                    var output = await quest.AwardPointsAsync(input, ct);
                    return TypedResults.Created($"/quest/awards/{output.AwardId}", output);
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("AwardQuestPoints")
            .WithSummary("Award quest points")
            .RequireAuthorization(AuthorizationPolicies.QuestAward);

        group
            .MapGet(
                "/awards",
                async (
                    HttpContext httpContext,
                    QuestService quest,
                    [Range(1, 100)] int limit = 20,
                    [MaxLength(200)] string? cursor = null,
                    CancellationToken ct = default
                ) =>
                {
                    var canManage = ProblemAuthorizationResultHandler.HasPermission(
                        httpContext.User,
                        Permissions.QuestManage
                    );
                    if (
                        !canManage
                        && !ProblemAuthorizationResultHandler.HasPermission(
                            httpContext.User,
                            Permissions.QuestAward
                        )
                    )
                    {
                        throw new AccessDeniedException();
                    }

                    return TypedResults.Ok(
                        await quest.ListAwardsAsync(limit, cursor, canManage, ct)
                    );
                }
            )
            .WithName("ListQuestAwards")
            .WithSummary("List quest awards");

        group
            .MapPost(
                "/awards/{awardId:guid}/cancel",
                async (
                    Guid awardId,
                    HttpContext httpContext,
                    QuestService quest,
                    CancellationToken ct
                ) =>
                {
                    var canManage = ProblemAuthorizationResultHandler.HasPermission(
                        httpContext.User,
                        Permissions.QuestManage
                    );
                    if (
                        !canManage
                        && !ProblemAuthorizationResultHandler.HasPermission(
                            httpContext.User,
                            Permissions.QuestAward
                        )
                    )
                    {
                        throw new AccessDeniedException();
                    }

                    await quest.CancelAwardAsync(awardId, canManage, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CancelQuestAward")
            .WithSummary("Cancel a quest award");

        return group;
    }
}
