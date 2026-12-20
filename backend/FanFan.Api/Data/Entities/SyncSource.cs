using System.Text.Json.Serialization;

namespace FanFan.Api.Data;

public enum SyncSource
{
    [JsonStringEnumMemberName("cosplay2")]
    Cosplay2,

    [JsonStringEnumMemberName("tcloud")]
    Tcloud,
}
