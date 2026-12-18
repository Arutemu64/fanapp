using System.Text.Json.Serialization;

namespace FanFan.Api.Data;

public enum NotificationType
{
    [JsonStringEnumMemberName("default")]
    Default,

    [JsonStringEnumMemberName("schedule_change")]
    ScheduleChange,

    [JsonStringEnumMemberName("schedule_subscription")]
    ScheduleSubscription,

    [JsonStringEnumMemberName("message")]
    Message,

    [JsonStringEnumMemberName("quest")]
    Quest,

    [JsonStringEnumMemberName("broadcast")]
    Broadcast,

    [JsonStringEnumMemberName("test")]
    Test,
}
