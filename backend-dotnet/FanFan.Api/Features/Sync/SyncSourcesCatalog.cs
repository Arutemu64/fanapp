using FanFan.Api.Data;

namespace FanFan.Api.Features.Sync;

internal static class SyncSourcesCatalog
{
    public static readonly IReadOnlyList<SyncSource> All = [SyncSource.Cosplay2, SyncSource.Tcloud];

    public static string ToWireValue(SyncSource source) =>
        source switch
        {
            SyncSource.Cosplay2 => "cosplay2",
            SyncSource.Tcloud => "tcloud",
            _ => throw new ArgumentOutOfRangeException(
                nameof(source),
                source,
                "Unknown sync source."
            ),
        };

    public static bool TryParse(string? raw, out SyncSource source)
    {
        switch (raw)
        {
            case "cosplay2":
                source = SyncSource.Cosplay2;
                return true;
            case "tcloud":
                source = SyncSource.Tcloud;
                return true;
            default:
                source = default;
                return false;
        }
    }
}
