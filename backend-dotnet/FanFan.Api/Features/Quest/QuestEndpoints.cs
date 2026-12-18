using FanFan.Api.Common;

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
            .WithName("get_quest")
            .WithContract(QuestResponses.GetQuest)
            .WithSummary("Get the quest");

        group
            .MapGet(
                "/history",
                async (
                    QuestService quest,
                    int limit = 20,
                    string? cursor = null,
                    CancellationToken ct = default
                ) => TypedResults.Ok(await quest.ListHistoryAsync(limit, cursor, ct))
            )
            .WithName("list_quest_history")
            .WithContract(QuestResponses.GetQuest)
            .WithSummary("List my quest awards");

        group
            .MapGet("/players", async (string q, QuestService quest, CancellationToken ct) =>
                TypedResults.Ok(await quest.FindPlayersAsync(q, ct))
            )
            .WithName("find_quest_players")
            .WithSummary("Find quest players")
            .RequireAuthorization(AuthorizationPolicies.QuestAward);

        group
            .MapGet(
                "/players/{number:int}",
                async (int number, QuestService quest, CancellationToken ct) =>
                    TypedResults.Ok(await quest.GetPlayerAsync(number, ct))
            )
            .WithName("get_quest_player")
            .WithContract(QuestResponses.GetQuestPlayer)
            .WithSummary("Get a quest player")
            .RequireAuthorization(AuthorizationPolicies.QuestAward);

        group
            .MapPost(
                "/awards",
                async (HttpContext httpContext, QuestService quest, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<AwardQuestPointsInput>(
                        httpContext,
                        ct
                    );
                    var output = await quest.AwardPointsAsync(input, ct);
                    return TypedResults.Created($"/quest/awards/{output.AwardId}", output);
                }
            )
            .WithName("award_quest_points")
            .WithContract(QuestResponses.AwardQuestPoints)
            .WithSummary("Award quest points")
            .Accepts<AwardQuestPointsInput>("application/json")
            .Produces<AwardQuestPointsOutput>(StatusCodes.Status201Created)
            .RequireAuthorization(AuthorizationPolicies.QuestAward);

        group
            .MapGet(
                "/awards",
                async (
                    HttpContext httpContext,
                    QuestService quest,
                    int limit = 20,
                    string? cursor = null,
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
            .WithName("list_quest_awards")
            .WithSummary("List quest awards");

        group
            .MapPost(
                "/awards/{award_id:guid}/cancel",
                async (
                    Guid award_id,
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

                    await quest.CancelAwardAsync(award_id, canManage, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("cancel_quest_award")
            .WithContract(QuestResponses.CancelQuestAward)
            .WithSummary("Cancel a quest award");

        return group;
    }
}
