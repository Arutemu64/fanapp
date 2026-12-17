using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Auth;

internal static partial class Names
{
    private static readonly HashSet<string> Exact = Load("ldnoobw_ru").Concat(Load("ldnoobw_en")).ToHashSet(StringComparer.Ordinal);
    private static readonly string[] Roots = Load("roots_ru").ToArray();

    [GeneratedRegex(@"\A[A-Za-zА-Яа-яЁё][A-Za-zА-Яа-яЁё0-9_]{2,24}\z")]
    private static partial Regex Valid();

    public static void Check(string name)
    {
        if (!Valid().IsMatch(name))
        {
            throw new InputValidationException([]);
        }

        var key = Fold(name);
        if (Exact.Contains(key) || Roots.Any(root => key.Contains(root, StringComparison.Ordinal)))
        {
            throw new ConstraintViolationException("USERNAME_PROFANITY");
        }
    }

    private static string Fold(string name)
    {
        var result = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
        {
            var index = "abcehkmoptxy013@$ё".IndexOf(c);
            var letter = index < 0 ? c : "абсенкмортхуоиеасе"[index];
            if (char.IsLetter(letter) && (result.Length == 0 || result[^1] != letter))
            {
                result.Append(letter);
            }
        }
        return result.ToString();
    }

    private static IEnumerable<string> Load(string file)
    {
        using var stream = typeof(Names).Assembly.GetManifestResourceStream($"FanFan.Api.Features.Auth.Words.{file}.txt");
        using var reader = new StreamReader(stream!);
        while (reader.ReadLine() is { } line)
        {
            if (!line.TrimStart().StartsWith('#') && Fold(line) is { Length: > 0 } key)
            {
                yield return key;
            }
        }
    }

    public static async Task<string> SuggestAsync(FanFanDbContext db)
    {
        while (true)
        {
            var name = $"Лис_{RandomNumberGenerator.GetHexString(8)}";
            var key = name.ToLowerInvariant();
            if (!await db.Set<Account>().AnyAsync(a => a.UsernameKey == key))
            {
                return name;
            }
        }
    }
}
