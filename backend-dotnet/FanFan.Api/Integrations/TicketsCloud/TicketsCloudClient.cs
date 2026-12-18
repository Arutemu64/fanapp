using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Integrations.TicketsCloud;

public sealed record ExternalTicket(
    string OrderId,
    string ExternalId,
    string Barcode,
    string EventId
);

public sealed record RevokedExternalTicket(string OrderId, string ExternalId);

public interface ITicketsCloudClient
{
    IAsyncEnumerable<ExternalTicket> FetchAllTicketsAsync(CancellationToken ct);

    IAsyncEnumerable<RevokedExternalTicket> FetchRevokedTicketsAsync(CancellationToken ct);

    Task<IReadOnlyList<ExternalTicket>> FetchOrderTicketsAsync(
        string orderId,
        CancellationToken ct
    );
}

public sealed partial class TicketsCloudClient(
    HttpClient httpClient,
    IOptions<FanFanOptions> options,
    TimeProvider clock,
    ILogger<TicketsCloudClient> logger
) : ITicketsCloudClient
{
    private const int DefaultPageSize = 200;
    private const int MaxAttempts = 3;
    private static readonly TimeSpan RetryBaseDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan RetryMaxDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryAfterMaxDelay = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    [LoggerMessage(
        1,
        LogLevel.Warning,
        "Retrying TicketsCloud request {Path} (attempt {Attempt}, delay {DelaySeconds}s)"
    )]
    private static partial void LogRetry(
        ILogger logger,
        string path,
        int attempt,
        double delaySeconds,
        Exception? exception
    );

    [LoggerMessage(2, LogLevel.Information, "TicketsCloud sync started ({PageCount} pages)")]
    private static partial void LogSyncStarted(ILogger logger, int pageCount);

    [LoggerMessage(3, LogLevel.Warning, "TicketsCloud order {OrderId} not found, ignoring")]
    private static partial void LogOrderNotFound(ILogger logger, string orderId);

    public async IAsyncEnumerable<ExternalTicket> FetchAllTicketsAsync(
        [EnumeratorCancellation] CancellationToken ct
    )
    {
        var firstPage = await GetAsync<OrdersResponse>(
            $"resources/orders?status=done&page=1&page_size={DefaultPageSize}",
            ct
        );
        LogSyncStarted(logger, firstPage.Pagination.Total);

        for (var page = 1; page <= firstPage.Pagination.Total; page++)
        {
            var result =
                page == 1
                    ? firstPage
                    : await GetAsync<OrdersResponse>(
                        $"resources/orders?status=done&page={page}&page_size={DefaultPageSize}",
                        ct
                    );

            foreach (var order in result.Data)
            {
                foreach (var ticket in ExtractTickets(order))
                {
                    yield return ticket;
                }
            }
        }
    }

    public async IAsyncEnumerable<RevokedExternalTicket> FetchRevokedTicketsAsync(
        [EnumeratorCancellation] CancellationToken ct
    )
    {
        var page = 1;
        var totalPages = 1;
        while (page <= totalPages)
        {
            var result = await GetAsync<RefundsResponse>(
                $"resources/refund_requests?status=approved&page={page}&page_size={DefaultPageSize}",
                ct
            );
            totalPages = result.Pagination.Total;
            foreach (var refund in result.Data)
            {
                foreach (var ticketId in refund.Tickets)
                {
                    yield return new RevokedExternalTicket(refund.Order, ticketId);
                }
            }

            page++;
        }
    }

    public async Task<IReadOnlyList<ExternalTicket>> FetchOrderTicketsAsync(
        string orderId,
        CancellationToken ct
    )
    {
        OrderResponse response;
        try
        {
            response = await GetAsync<OrderResponse>(
                $"resources/orders/{Uri.EscapeDataString(orderId)}",
                ct
            );
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            LogOrderNotFound(logger, orderId);
            return [];
        }

        return ExtractTickets(response.Data).ToList();
    }

    private async Task<T> GetAsync<T>(string relativeUrl, CancellationToken ct)
    {
        var apiKey = options.Value.Tcloud.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("TicketsCloud API key is not configured.");
        }

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, relativeUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("key", apiKey);

            HttpResponseMessage? response = null;
            try
            {
                response = await httpClient.SendAsync(request, ct);
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(ct);
                    return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct)
                        ?? throw new JsonException(
                            $"Empty JSON response from TicketsCloud for {relativeUrl}."
                        );
                }

                if (attempt >= MaxAttempts || !IsRetryableStatus(response.StatusCode))
                {
                    response.EnsureSuccessStatusCode();
                }

                var delay = ComputeRetryDelay(response.Headers.RetryAfter, attempt);
                if (delay > RetryAfterMaxDelay)
                {
                    response.EnsureSuccessStatusCode();
                }

                LogRetry(logger, relativeUrl, attempt, delay.TotalSeconds, null);
                await Task.Delay(delay, ct);
            }
            catch (HttpRequestException ex) when (attempt < MaxAttempts && response is null)
            {
                var delay = ComputeRetryDelay(retryAfter: null, attempt);
                LogRetry(logger, relativeUrl, attempt, delay.TotalSeconds, ex);
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException ex)
                when (attempt < MaxAttempts && !ct.IsCancellationRequested)
            {
                var delay = ComputeRetryDelay(retryAfter: null, attempt);
                LogRetry(logger, relativeUrl, attempt, delay.TotalSeconds, ex);
                await Task.Delay(delay, ct);
            }
            finally
            {
                response?.Dispose();
            }
        }
    }

    private static IEnumerable<ExternalTicket> ExtractTickets(OrderDto order)
    {
        if (!string.Equals(order.Status, "done", StringComparison.Ordinal))
        {
            yield break;
        }

        foreach (var ticket in order.Tickets)
        {
            if (!string.IsNullOrEmpty(ticket.Barcode))
            {
                yield return new ExternalTicket(order.Id, ticket.Id, ticket.Barcode, order.Event);
            }
        }
    }

    private static bool IsRetryableStatus(HttpStatusCode statusCode) =>
        statusCode
            is HttpStatusCode.TooManyRequests
                or HttpStatusCode.InternalServerError
                or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout;

    private TimeSpan ComputeRetryDelay(RetryConditionHeaderValue? retryAfter, int attempt)
    {
        if (retryAfter?.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        if (retryAfter?.Date is { } date)
        {
            var wait = date - clock.GetUtcNow();
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }

        var exponential = RetryBaseDelay.TotalSeconds * Math.Pow(2, attempt - 1);
        var capped = Math.Min(RetryMaxDelay.TotalSeconds, exponential);
        var jitter = 0.5 + Random.Shared.NextDouble();
        return TimeSpan.FromSeconds(capped * jitter);
    }

    private sealed record PaginationDto(int Page, int PageSize, int Total);

    private sealed record TicketDto(string Id, string? Barcode);

    private sealed record OrderDto(string Id, string Status, string Event, List<TicketDto> Tickets);

    private sealed record OrderResponse(OrderDto Data);

    private sealed record OrdersResponse(List<OrderDto> Data, PaginationDto Pagination);

    private sealed record RefundDto(string Id, string Order, List<string> Tickets);

    private sealed record RefundsResponse(List<RefundDto> Data, PaginationDto Pagination);
}
