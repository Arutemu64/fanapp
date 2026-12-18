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
            .WithName("get_voting_status")
            .WithSummary("Get current voting state")
            .AllowAnonymous();

        group
            .MapGet("/nominations", async (VotingService voting, CancellationToken ct) =>
                TypedResults.Ok(await voting.ListNominationsAsync(ct))
            )
            .WithName("list_voting_nominations")
            .WithSummary("List all nominations for the current vote")
            .AllowAnonymous();

        group
            .MapGet(
                "/nominations/{nomination_code}",
                async (string nomination_code, VotingService voting, CancellationToken ct) =>
                    TypedResults.Ok(await voting.GetNominationAsync(nomination_code, ct))
            )
            .WithName("get_voting_nomination")
            .WithContract(VotingResponses.GetVotingNomination)
            .WithSummary("Get voting nomination details")
            .AllowAnonymous();

        group
            .MapPost(
                "/votes",
                async (HttpContext httpContext, VotingService voting, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<AddVoteInput>(
                        httpContext,
                        ct
                    );
                    var output = await voting.AddVoteAsync(input, ct);
                    return TypedResults.Created($"/voting/votes/{output.VoteId}", output);
                }
            )
            .WithName("add_vote")
            .WithContract(VotingResponses.AddVote)
            .WithSummary("Cast a vote")
            .Accepts<AddVoteInput>("application/json")
            .Produces<AddVoteOutput>(StatusCodes.Status201Created)
            .RequireAuthorization();

        group
            .MapDelete(
                "/votes/{vote_id:guid}",
                async (Guid vote_id, VotingService voting, CancellationToken ct) =>
                {
                    await voting.CancelVoteAsync(vote_id, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("cancel_vote")
            .WithContract(VotingResponses.CancelVote)
            .WithSummary("Cancel a vote")
            .RequireAuthorization();

        group
            .MapGet("/dashboard", async (VotingService voting, CancellationToken ct) =>
                TypedResults.Ok(await voting.GetDashboardAsync(ct))
            )
            .WithName("get_voting_dashboard")
            .WithSummary("Get the organizer voting dashboard")
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        group
            .MapPut(
                "/time-range",
                async (HttpContext httpContext, VotingService voting, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<SetVotingTimeRangeInput>(
                            httpContext,
                            ct
                        );
                    await voting.SetTimeRangeAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("set_voting_time_range")
            .WithContract(VotingResponses.SetVotingTimeRange)
            .WithSummary("Set voting time range")
            .Accepts<SetVotingTimeRangeInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        group
            .MapPatch(
                "/nominations/{nomination_id:guid}",
                async (
                    Guid nomination_id,
                    HttpContext httpContext,
                    VotingService voting,
                    CancellationToken ct
                ) =>
                {
                    var body = await InputModelBinder.BindAndValidateAsync<UpdateNominationBody>(
                        httpContext,
                        ct
                    );
                    if (body.IsVotable.HasValue)
                    {
                        await voting.SetNominationVotableAsync(
                            nomination_id,
                            body.IsVotable.Value,
                            ct
                        );
                    }

                    return TypedResults.NoContent();
                }
            )
            .WithName("update_nomination")
            .WithContract(VotingResponses.UpdateNomination)
            .WithSummary("Update a nomination")
            .Accepts<UpdateNominationBody>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        group
            .MapPost("/contest/draw", async (VotingService voting, CancellationToken ct) =>
                TypedResults.Ok(await voting.DrawContestWinnerAsync(ct))
            )
            .WithName("draw_voting_contest_winner")
            .WithSummary("Draw a random voting-contest winner")
            .RequireAuthorization(AuthorizationPolicies.VotingManage);

        return group;
    }
}
