using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Users;

public static partial class UsernameCatalog
{
    internal const string Pattern = @"[A-Za-zА-Яа-яЁё][A-Za-zА-Яа-яЁё0-9_]{2,24}";
    public const int MinLength = 3;
    public const int MaxLength = 25;
    private const int MaxSuggestionAttempts = 500;
    private const int MaxNumberAttempts = 5;

    private static readonly (string Masculine, string Feminine)[] RussianAdjectives =
    [
        ("Алый", "Алая"),
        ("Бодрый", "Бодрая"),
        ("Бойкий", "Бойкая"),
        ("Бравый", "Бравая"),
        ("Важный", "Важная"),
        ("Гордый", "Гордая"),
        ("Дерзкий", "Дерзкая"),
        ("Добрый", "Добрая"),
        ("Дикий", "Дикая"),
        ("Звонкий", "Звонкая"),
        ("Золотой", "Золотая"),
        ("Лазурный", "Лазурная"),
        ("Ледяной", "Ледяная"),
        ("Лесной", "Лесная"),
        ("Лиловый", "Лиловая"),
        ("Лихой", "Лихая"),
        ("Ловкий", "Ловкая"),
        ("Лунный", "Лунная"),
        ("Медный", "Медная"),
        ("Милый", "Милая"),
        ("Морской", "Морская"),
        ("Мудрый", "Мудрая"),
        ("Мятный", "Мятная"),
        ("Небесный", "Небесная"),
        ("Неоновый", "Неоновая"),
        ("Ночной", "Ночная"),
        ("Огненный", "Огненная"),
        ("Пушистый", "Пушистая"),
        ("Резвый", "Резвая"),
        ("Рыжий", "Рыжая"),
        ("Смелый", "Смелая"),
        ("Снежный", "Снежная"),
        ("Сонный", "Сонная"),
        ("Тайный", "Тайная"),
        ("Тихий", "Тихая"),
        ("Хитрый", "Хитрая"),
        ("Шустрый", "Шустрая"),
        ("Юркий", "Юркая"),
        ("Яркий", "Яркая"),
        ("Ясный", "Ясная"),
    ];

    private static readonly string[] MasculineNouns =
    [
        "Барсук",
        "Ворон",
        "Вихрь",
        "Волк",
        "Герой",
        "Гром",
        "Грифон",
        "Дракон",
        "Енот",
        "Капитан",
        "Кит",
        "Кот",
        "Кракен",
        "Леденец",
        "Лис",
        "Маг",
        "Мечник",
        "Метеор",
        "Ниндзя",
        "Пиксель",
        "Пилот",
        "Пингвин",
        "Пончик",
        "Призрак",
        "Пудинг",
        "Рамен",
        "Ронин",
        "Рыцарь",
        "Самурай",
        "Сокол",
        "Страж",
        "Сурок",
        "Сыщик",
        "Тайфун",
        "Тануки",
        "Тигр",
        "Феникс",
        "Филин",
        "Хомяк",
        "Шторм",
    ];

    private static readonly string[] FeminineNouns =
    [
        "Акула",
        "Буря",
        "Ведунья",
        "Виверна",
        "Вишня",
        "Волна",
        "Волчица",
        "Вспышка",
        "Вьюга",
        "Героиня",
        "Гроза",
        "Дриада",
        "Звезда",
        "Ириска",
        "Искра",
        "Касатка",
        "Катана",
        "Кобра",
        "Комета",
        "Кошка",
        "Лань",
        "Лиса",
        "Лучница",
        "Медуза",
        "Метель",
        "Молния",
        "Панда",
        "Пантера",
        "Пастила",
        "Пчела",
        "Ракета",
        "Русалка",
        "Рысь",
        "Сакура",
        "Сирена",
        "Сова",
        "Сойка",
        "Тень",
        "Химера",
        "Чайка",
    ];

    private static readonly HashSet<string> ExactProfanity = LoadWordList("ldnoobw_ru")
        .Concat(LoadWordList("ldnoobw_en"))
        .ToHashSet(StringComparer.Ordinal);

    private static readonly string[] ProfanityRoots = LoadWordList("roots_ru").ToArray();

    [GeneratedRegex(
        @"\A" + Pattern + @"\z",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ValidUsernamePattern();

    public static bool IsValidFormat(string username) =>
        !string.IsNullOrEmpty(username) && ValidUsernamePattern().IsMatch(username);

    public static void EnsureClean(string username)
    {
        var folded = Fold(username);
        if (
            ExactProfanity.Contains(folded)
            || ProfanityRoots.Any(root => folded.Contains(root, StringComparison.Ordinal))
        )
        {
            throw new ConstraintViolationException(ErrorCodes.UsernameProfanity);
        }
    }

    public static string GenerateCandidate()
    {
        var (masculine, feminine) = RussianAdjectives[
            RandomNumberGenerator.GetInt32(RussianAdjectives.Length)
        ];
        string adjective;
        string[] nouns;
        if (RandomNumberGenerator.GetInt32(2) == 1)
        {
            adjective = feminine;
            nouns = FeminineNouns;
        }
        else
        {
            adjective = masculine;
            nouns = MasculineNouns;
        }

        var noun = nouns[RandomNumberGenerator.GetInt32(nouns.Length)];
        var suffix = RandomNumberGenerator
            .GetInt32(100)
            .ToString("D2", CultureInfo.InvariantCulture);
        return string.Concat(adjective, noun, suffix);
    }

    public static async Task<string> SuggestAvailableAsync(
        FanFanDbContext db,
        CancellationToken cancellationToken
    )
    {
        for (var attempt = 0; attempt < MaxSuggestionAttempts; attempt++)
        {
            var candidate = GenerateCandidate();
            var lower = candidate.ToLowerInvariant();
            var taken = await db
                .Users.AsNoTracking()
                .AnyAsync(u => FanFanDbContext.Lower(u.Username) == lower, cancellationToken);
            if (!taken)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Could not generate a unique username candidate.");
    }

    public static async Task InsertWithUniqueNumberAsync(
        FanFanDbContext db,
        UserEntity user,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        var now = clock.GetUtcNow();
        user.CreatedAt = now;
        user.UpdatedAt = now;

        for (var attempt = 0; attempt < MaxNumberAttempts; attempt++)
        {
            if (attempt > 0)
            {
                user.Number = UserEntity.GenerateUserNumber();
            }

            if (db.Entry(user).State == EntityState.Detached)
            {
                db.Users.Add(user);
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException ex)
                when (ex.InnerException
                        is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
                )
            {
                db.Entry(user).State = EntityState.Detached;

                if (
                    string.Equals(
                        pg.ConstraintName,
                        "IX_Users_Number",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    continue;
                }

                if (
                    string.Equals(
                        pg.ConstraintName,
                        "IX_Users_Email",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new ConflictException(ErrorCodes.EmailAlreadyExists);
                }

                if (
                    string.Equals(
                        pg.ConstraintName,
                        "IX_Users_Username_Lower",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new ConflictException(ErrorCodes.UsernameAlreadyTaken);
                }

                throw new ConflictException(ErrorCodes.UserAlreadyExists);
            }
        }

        throw new InvalidOperationException("Could not allocate a unique six-digit user number.");
    }

    private static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var ch in text.ToLowerInvariant())
        {
            var index = "abcehkmoptxy013@$ё".IndexOf(ch);
            var letter = index < 0 ? ch : "абсенкмортхуоиеасе"[index];
            if (char.IsLetter(letter) && (result.Length == 0 || result[^1] != letter))
            {
                result.Append(letter);
            }
        }

        return result.ToString();
    }

    private static IEnumerable<string> LoadWordList(string resourceName)
    {
        using var stream = typeof(UsernameCatalog).Assembly.GetManifestResourceStream(
            $"FanFan.Api.Features.Users.Words.{resourceName}.txt"
        )
            ?? throw new InvalidOperationException(
                $"Missing embedded profanity wordlist '{resourceName}'."
            );
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (!line.TrimStart().StartsWith('#') && Fold(line) is { Length: > 0 } folded)
            {
                yield return folded;
            }
        }
    }
}
