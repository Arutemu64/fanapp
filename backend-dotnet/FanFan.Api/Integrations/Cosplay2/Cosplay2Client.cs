using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Integrations.Cosplay2;

public sealed record ExternalNomination(int ExternalId, string Code, string Title);

public sealed record ExternalParticipant(
    int ExternalId,
    int NominationExternalId,
    int? VotingNumber,
    string VotingTitle
);

public interface ICosplay2Client
{
    Task<IReadOnlyList<ExternalNomination>> FetchNominationsAsync(CancellationToken ct);

    Task<IReadOnlyList<ExternalParticipant>> FetchParticipantsAsync(CancellationToken ct);
}

public sealed class Cosplay2Client(HttpClient httpClient, IOptions<FanFanOptions> options)
    : ICosplay2Client
{
    private const string ApprovedStatus = "approved";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public async Task<IReadOnlyList<ExternalNomination>> FetchNominationsAsync(CancellationToken ct)
    {
        var topics = await GetAsync<List<TopicPayload>>("topics/get_list", ct);
        return topics.Select(t => new ExternalNomination(t.Id, t.CardCode, t.Title)).ToList();
    }

    public async Task<IReadOnlyList<ExternalParticipant>> FetchParticipantsAsync(
        CancellationToken ct
    )
    {
        var requests = await GetAsync<List<RequestPayload>>("topics/get_all_requests", ct);
        var participants = new List<ExternalParticipant>();
        foreach (var request in requests)
        {
            if (
                !string.Equals(request.Status, ApprovedStatus, StringComparison.Ordinal)
                || string.IsNullOrEmpty(request.VotingTitle)
            )
            {
                continue;
            }

            participants.Add(
                new ExternalParticipant(
                    request.Id,
                    request.TopicId,
                    request.VotingNumber,
                    request.VotingTitle
                )
            );
        }

        return participants;
    }

    private async Task<T> GetAsync<T>(string relativePath, CancellationToken ct)
    {
        var config = options.Value.Cosplay2;
        if (!config.IsConfigured)
        {
            throw new InvalidOperationException("Cosplay2 integration is not configured.");
        }

        var url = new Uri($"https://{config.Subdomain}.cosplay2.ru/api/{relativePath}");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-API-Key", config.ApiKey);
        request.Headers.Add("X-API-Secret", config.ApiSecret);

        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            ct
        );
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct)
            ?? throw new InvalidOperationException(
                $"Cosplay2 returned an empty body for {relativePath}."
            );
    }

    private sealed record TopicPayload(
        int Id,
        [property: JsonPropertyName("card_code")] string CardCode,
        string Title
    );

    private sealed record RequestPayload(
        int Id,
        [property: JsonPropertyName("topic_id")] int TopicId,
        [property: JsonPropertyName("voting_number")] int? VotingNumber,
        [property: JsonPropertyName("voting_title")] string? VotingTitle,
        string Status
    );
}
