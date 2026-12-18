using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Voting;

internal static class VotingResponses
{
    internal static void GetVotingNomination(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("Nomination not found.", "ProblemDetails", doc));
    }

    internal static void AddVote(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("Participant not found.", "ProblemDetails", doc)
        );
        responses.TryAdd(
            "409",
            ProblemRefResponse("Already voted in this nomination.", "ProblemDetails", doc)
        );
        if (
            responses.TryGetValue("201", out var voteCreatedRaw)
            && voteCreatedRaw is OpenApiResponse voteCreated
        )
        {
            voteCreated.Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
            {
                ["Location"] = StringHeader("The cast vote."),
            };
        }
    }

    internal static void CancelVote(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("No vote found to cancel.", "ProblemDetails", doc)
        );
    }

    internal static void SetVotingTimeRange(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("Festival settings not found.", "ProblemDetails", doc)
        );
    }

    internal static void UpdateNomination(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("Nomination not found.", "ProblemDetails", doc));
    }
}
