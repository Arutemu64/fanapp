using Sodium;

namespace FanFan.Api.Features.Auth;

public sealed class Argon2idHasher : IDisposable
{
    // Match the Python service's memory budget across concurrent requests.
    private readonly SemaphoreSlim _slot = new(1, 1);
    private const int MemoryBytes = 64 * 1024 * 1024;
    private const int Passes = 3;

    public Task<string> HashAsync(string password, CancellationToken ct) =>
        RunAsync(() => PasswordHash.ArgonHashString(password, Passes, MemoryBytes), ct);

    public Task<bool> VerifyAsync(string hash, string password, CancellationToken ct) =>
        RunAsync(
            () =>
                hash.StartsWith("$argon2id$", StringComparison.Ordinal)
                && PasswordHash.ArgonHashStringVerify(hash, password),
            ct
        );

    private async Task<T> RunAsync<T>(Func<T> operation, CancellationToken ct)
    {
        await _slot.WaitAsync(ct);
        try
        {
            return operation();
        }
        finally
        {
            _slot.Release();
        }
    }

    public void Dispose() => _slot.Dispose();
}
