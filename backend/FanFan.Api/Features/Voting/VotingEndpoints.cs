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
            .WithName("GetVotingNomination")
            .WithContract(VotingResponses.GetVotingNomination)
            .WithSummary("Get voting nomination details")
            .AllowAnonymous();

        group
            .MapPost(
                "/votes",
                async (HttpContext httpContext, VotingService voting, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<AddVoteRequest>(
                        httpContext,
                        ct
                    );
                    var output = await voting.AddVoteAsync(input, ct);
                    return TypedResults.Created($"/voting/votes/{output.VoteId}", output);
                }
            )
            .WithName("AddVote")
            .WithContract(VotingResponses.AddVote)
            .WithSummary("Cast a vote")
            .Accepts<AddVoteRequest>("application/json")
            .Produces<AddVoteResponse>(StatusCodes.Status201Created)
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
            .WithName("CancelVote")
            .WithContract(VotingResponses.CancelVote)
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
                async (HttpContext httpContext, VotingService voting, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<SetVotingTimeRangeRequest>(
                            httpContext,
                            ct
                        );
                    await voting.SetTimeRangeAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("SetVotingTimeRange")
            .WithContract(VotingResponses.SetVotingTimeRange)
            .WithSummary("Set voting time range")
            .Accepts<SetVotingTimeRangeRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        group
            .MapPatch(
                "/nominations/{nominationId:guid}",
                async (
                    Guid nominationId,
                    HttpContext httpContext,
                    VotingService voting,
                    CancellationToken ct
                ) =>
                {
                    var body = await InputModelBinder.BindAndValidateAsync<UpdateNominationRequest>(
                        httpContext,
                        ct
                    );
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
            .WithName("UpdateNomination")
            .WithContract(VotingResponses.UpdateNomination)
            .WithSummary("Update a nomination")
            .Accepts<UpdateNominationRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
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
