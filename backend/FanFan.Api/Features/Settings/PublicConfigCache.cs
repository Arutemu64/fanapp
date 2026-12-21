using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace FanFan.Api.Features.Settings;

public sealed class PublicConfigCache(HybridCache cache, IServiceScopeFactory scopes)
{
    private static readonly HybridCacheEntryOptions Options = new()
    {
        LocalCacheExpiration = TimeSpan.FromMinutes(1),
        Flags = HybridCacheEntryFlags.DisableDistributedCache,
    };

    private volatile string _key = NewKey();

    private static string NewKey() => $"config:public:{Guid.NewGuid():N}";

    // In-flight reads can finish without replacing the new generation.
    public void Invalidate() => _key = NewKey();

    public ValueTask<PublicConfigResponse> ReadAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync(_key, scopes, LoadAsync, Options, cancellationToken: ct);

    private static async ValueTask<PublicConfigResponse> LoadAsync(
        IServiceScopeFactory factory,
        CancellationToken cancellationToken
    )
    {
        await using var scope = factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var deployment = scope.ServiceProvider.GetRequiredService<PublicDeploymentResponse>();
        var settings = await db
            .FestivalSettings.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == FestivalSettingsEntity.SingletonId,
                cancellationToken
            )
            ?? throw new AppSettingsNotFoundException();

        return SettingsService.ProjectPublicConfig(settings, deployment);
    }
}
