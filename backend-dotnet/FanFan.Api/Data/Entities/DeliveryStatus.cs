namespace FanFan.Api.Data;

public enum DeliveryStatus
{
    Pending,
    Sending,
    Accepted,
    Skipped,
    Failed,
    Retry,
    Ambiguous,
}
