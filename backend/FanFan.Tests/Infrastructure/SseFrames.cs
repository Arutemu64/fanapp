using System.Text.Json;
using Xunit;

namespace FanFan.Tests;

internal static class SseFrames
{
    internal static async Task<JsonElement> ReadFrameAsync(
        StreamReader reader,
        string expected,
        CancellationToken ct
    )
    {
        while (true)
        {
            var name = await reader.ReadLineAsync(ct);
            var data = await reader.ReadLineAsync(ct);
            Assert.NotNull(data);
            Assert.StartsWith("data: ", data, StringComparison.Ordinal);
            Assert.Equal("", await reader.ReadLineAsync(ct));
            if (name != "event: ping")
            {
                Assert.Equal($"event: {expected}", name);
                return JsonSerializer.Deserialize<JsonElement>(data[6..]);
            }
        }
    }
}
