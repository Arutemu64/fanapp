namespace FanFan.Api.Features.Auth;

internal static class PasswordPolicy
{
    internal const int MinimumLength = 15;

    // Compare whole passwords locally. Never send credentials to a third party.
    private static readonly string[] CommonSequences =
    [
        "123456789012345678901234567890",
        "012345678901234567890123456789",
        "abcdefghijklmnopqrstuvwxyz",
        "qwertyuiopasdfghjklzxcvbnm",
        "йцукенгшщзхъфывапролджэячсмитьбю",
        "password1234567890",
        "qwerty1234567890",
        "1234567890qwertyuiop",
        "пароль1234567890",
    ];

    internal static bool IsAllowed(string password, string email, string username)
    {
        var value = password.Trim();
        if (
            password.Length > 128
            || value.EnumerateRunes().Count() < MinimumLength
            || value.Equals(email, StringComparison.OrdinalIgnoreCase)
            || value.Equals(username, StringComparison.OrdinalIgnoreCase)
            || CommonSequences.Any(sequence =>
                sequence.Contains(value, StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            return false;
        }

        for (var period = 1; period <= value.Length / 2; period++)
        {
            if (
                value.Length % period == 0
                && value.AsSpan(period).SequenceEqual(value.AsSpan(0, value.Length - period))
            )
            {
                return false;
            }
        }

        return true;
    }
}
