using System.Security.Cryptography;
using System.Text;

namespace FanFan.Api.Features.Notifications;

public static class NotificationFormatting
{
    private const string DefaultButtonLabel = "🌐 Открыть приложение";

    // RFC 9562 / 4122 URL namespace used by Python's uuid.NAMESPACE_URL.
    private static readonly Guid UrlNamespace = new("6ba7b811-9dad-11d1-80b4-00c04fd430c8");

    // Keep labels within VK's 40-character button limit.
    private static readonly Dictionary<string, string> ButtonLabelsByPath = new(
        StringComparer.Ordinal
    )
    {
        ["/schedule"] = "📅 Открыть программу",
        ["/schedule/changes"] = "📅 Изменения в программе",
        ["/notifications"] = "🔔 Все уведомления",
        ["/profile/notifications"] = "⚙️ Настройки уведомлений",
    };

    public static string ButtonLabelFor(string? path) =>
        path is not null && ButtonLabelsByPath.TryGetValue(path, out var label)
            ? label
            : DefaultButtonLabel;

    public static string Pluralize(int count, string one, string few, string many)
    {
        var abs = Math.Abs(count);
        var mod100 = abs % 100;
        if (mod100 is >= 11 and <= 19)
        {
            return many;
        }

        return (abs % 10) switch
        {
            1 => one,
            >= 2 and <= 4 => few,
            _ => many,
        };
    }

    public static string FormatPoints(int amount) =>
        $"{amount} {Pluralize(amount, "балл", "балла", "баллов")}";

    public static Guid NotificationIdForMailing(Guid mailingId, Guid userId) =>
        CreateUuidV5(UrlNamespace, $"notification:{mailingId}:{userId}");

    public static Guid ScheduleNotificationIdFor(
        Guid scheduleChangeId,
        Guid userId,
        string discriminator
    ) =>
        CreateUuidV5(
            UrlNamespace,
            $"schedule_notification:{scheduleChangeId}:{userId}:{discriminator}"
        );

    private static Guid CreateUuidV5(Guid namespaceId, string name)
    {
        var namespaceBytes = namespaceId.ToByteArray(bigEndian: true);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var combined = new byte[namespaceBytes.Length + nameBytes.Length];
        namespaceBytes.CopyTo(combined, 0);
        nameBytes.CopyTo(combined, namespaceBytes.Length);

#pragma warning disable CA5350 // SHA-1 is mandated by RFC 9562 for deterministic UUIDv5 IDs.
        Span<byte> hash = SHA1.HashData(combined);
#pragma warning restore CA5350
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }
}
