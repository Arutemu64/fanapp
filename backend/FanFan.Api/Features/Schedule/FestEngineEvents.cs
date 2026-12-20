using System.Globalization;
using System.Text.RegularExpressions;

namespace FanFan.Api.Features.Schedule;

public enum StageConsoleAction
{
    SetCurrent,
    Skip,
    Unskip,
    Move,
    Unmove,
}

public sealed record StageConsoleActionInput(
    StageConsoleAction Action,
    int Number,
    int? AfterNumber = null
);

public static partial class FestEngineEvents
{
    // A show cue arriving later than this would move "now on stage" backwards.
    public static readonly TimeSpan CueMaxAge = TimeSpan.FromSeconds(60);

    private static readonly HashSet<string> StageRowTypes = new(StringComparer.Ordinal)
    {
        "track",
        "dup",
    };

    private static readonly HashSet<string> CueTypes = new(StringComparer.Ordinal)
    {
        "row.show",
        "row.play",
    };

    private static readonly Dictionary<string, StageConsoleAction> ActionMap = new(
        StringComparer.Ordinal
    )
    {
        ["row.show"] = StageConsoleAction.SetCurrent,
        ["row.play"] = StageConsoleAction.SetCurrent,
        ["row.skip"] = StageConsoleAction.Skip,
        ["row.unskip"] = StageConsoleAction.Unskip,
        ["row.move"] = StageConsoleAction.Move,
        ["row.unmove"] = StageConsoleAction.Unmove,
    };

    [GeneratedRegex(@"^\d+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LeadingDigitsRegex();

    public static bool IsCueType(string type) => CueTypes.Contains(type);

    public static int? ParseNumber(string? num)
    {
        if (string.IsNullOrEmpty(num))
        {
            return null;
        }

        var match = LeadingDigitsRegex().Match(num);
        if (!match.Success)
        {
            return null;
        }

        return int.TryParse(
            match.Value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsed
        )
            ? parsed
            : null;
    }

    public static StageConsoleActionInput? ToActionInput(FestEngineEvent evt)
    {
        if (!ActionMap.TryGetValue(evt.Type, out var action))
        {
            return null;
        }

        var row = evt.Data.Row;
        if (row is null)
        {
            return null;
        }

        if (
            action == StageConsoleAction.SetCurrent
            && (row.RowType is null || !StageRowTypes.Contains(row.RowType))
        )
        {
            return null;
        }

        var number = ParseNumber(row.Num);
        if (number is null)
        {
            return null;
        }

        var afterNumber = ParseNumber(evt.Data.AfterNum);
        if (action is StageConsoleAction.Move or StageConsoleAction.Unmove && afterNumber is null)
        {
            return null;
        }

        return new StageConsoleActionInput(action, number.Value, afterNumber);
    }
}
