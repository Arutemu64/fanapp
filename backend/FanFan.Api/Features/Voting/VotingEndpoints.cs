using FanFan.Api.Common;

namespace FanFan.Api.Features.Voting;

public static class VotingEndpoints
{
    public static RouteGroupBuilder MapVotingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/voting").WithTags("Voting");

        group
            .MapGet("/status", async (VotingService voting, CancellationToken ct) =>
                TypedResults.Ok(await voting.GetStatusAsync(ct))
            )
            .WithName("GetVotingStatus")
            .WithSummary("Get current voting state")
            .AllowAnonymous();

        group
            .MapGet("/nominations", async (VotingService voting, CancellationToken ct) =>
                TypedResults.Ok(await voting.ListNominationsAsync(ct))
            )
            .WithName("ListVotingNominations")
            .WithSummary("List all nominations for the current vote")
            .AllowAnonymous();

        group
            .MapGet(
                "/nominations/{nominationCode}",
                async (string nominationCode, VotingService voting, CancellationToken ct) =>
                    TypedResults.Ok(await voting.GetNominationAsync(nominationCode, ct))
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetVotingNomination")
            .WithSummary("Get voting nomination details")
            .AllowAnonymous();

        group
            .MapPost(
                "/votes",
                async (AddVoteRequest input, VotingService voting, CancellationToken ct) =>
                {
                    var output = await voting.AddVoteAsync(input, ct);
                    return TypedResults.Created($"/voting/votes/{output.VoteId}", output);
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("AddVote")
            .WithSummary("Cast a vote")
            .RequireAuthorization();

        group
            .MapDelete(
                "/votes/{voteId:guid}",
                async (Guid voteId, VotingService voting, CancellationToken ct) =>
                {
                    await voting.CancelVoteAsync(voteId, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("CancelVote")
            .WithSummary("Cancel a vote")
            .RequireAuthorization();

        group
            .MapGet("/dashboard", async (VotingService voting, CancellationToken ct) =>
                TypedResults.Ok(await voting.GetDashboardAsync(ct))
            )
            .WithName("GetVotingDashboard")
            .WithSummary("Get the organizer voting dashboard")
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        group
            .MapPut(
                "/time-range",
                async (
                    SetVotingTimeRangeRequest input,
                    VotingService voting,
                    CancellationToken ct
                ) =>
                {
                    await voting.SetTimeRangeAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("SetVotingTimeRange")
            .WithSummary("Set voting time range")
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        group
            .MapPatch(
                "/nominations/{nominationId:guid}",
                async (
                    Guid nominationId,
                    UpdateNominationRequest body,
                    VotingService voting,
                    CancellationToken ct
                ) =>
                {
                    if (body.IsVotable.HasValue)
                    {
                        await voting.SetNominationVotableAsync(
                            nominationId,
                            body.IsVotable.Value,
                            ct
                        );
                    }

                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("UpdateNomination")
            .WithSummary("Update a nomination")
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        group
            .MapPost("/contest/draw", async (VotingService voting, CancellationToken ct) =>
                TypedResults.Ok(await voting.DrawContestWinnerAsync(ct))
            )
            .WithName("DrawVotingContestWinner")
            .WithSummary("Draw a random voting-contest winner")
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        return group;
    }
}
