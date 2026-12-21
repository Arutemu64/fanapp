using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using FanFan.Api.Common;
using Microsoft.Extensions.Caching.Hybrid;

namespace FanFan.Api.Features.Schedule;

public sealed class ScheduleCache(HybridCache cache, IServiceScopeFactory scopes)
{
    private static readonly HybridCacheEntryOptions Options = new()
    {
        LocalCacheExpiration = TimeSpan.FromSeconds(30),
        Flags = HybridCacheEntryFlags.DisableDistributedCache,
    };

    private volatile string _key = NewKey();

    private static string NewKey() => $"schedule:public:{Guid.NewGuid():N}";

    // A fill already in progress can only populate its old key, which expires on its own.
    public void Invalidate() => _key = NewKey();

    internal ValueTask<Snapshot> ReadAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync(
            _key,
            scopes,
            static async (factory, token) =>
            {
                // The shared fill can outlive the request that started it.
                await using var scope = factory.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<ScheduleService>();
                return new Snapshot(await service.ReadAsync(token));
            },
            Options,
            cancellationToken: ct
        );

    [ImmutableObject(true)]
    internal sealed class Snapshot
    {
        public ReadOnlyMemory<byte> Payload { get; }
        public string ETag { get; }

        public Snapshot(ScheduleResponse schedule)
        {
            Payload = JsonSerializer.SerializeToUtf8Bytes(schedule, FanFanJson.DefaultOptions);
            ETag = $"\"{Convert.ToHexStringLower(SHA256.HashData(Payload.Span))}\"";
        }
    }
}
