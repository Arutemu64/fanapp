using System.Text.Json.Serialization;

namespace FanFan.Api.Data;

public enum SyncTrigger
{
    [JsonStringEnumMemberName("manual")]
    Manual,

    [JsonStringEnumMemberName("scheduled")]
    Scheduled,

    [JsonStringEnumMemberName("cli")]
    Cli,
}
