using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Schedule;

public sealed record ImportScheduleForm(IFormFile File) : IInputModel;

public sealed record ScheduleRow(
    ScheduleEntryType Type,
    string Title,
    int? Number = null,
    int DurationSeconds = 0,
    string? NominationTitle = null
);

public enum InvalidScheduleFileReason
{
    UnreadableFile,
    MissingColumns,
    EmptyFile,
    EmptyCell,
    InvalidNumber,
    DuplicateNumber,
    DurationNotPositive,
    InvalidType,
    BlockRowWithEventData,
    FileTooLarge,
    UnsupportedFileType,
}

public sealed record InvalidScheduleFileProblem(
    string Type,
    string Title,
    int Status,
    string Code,
    InvalidScheduleFileReason Reason,
    string[]? Columns = null,
    string? Column = null,
    int? Row = null,
    int? Number = null
);

public static class ScheduleSpreadsheet
{
    private const int MaxBytes = 5 * 1024 * 1024;
    private static readonly string[] Columns =
    [
        "type",
        "number",
        "title",
        "duration_seconds",
        "nomination_title",
    ];
    private static readonly string[] EventColumns =
    [
        "number",
        "duration_seconds",
        "nomination_title",
    ];

    public static async Task<List<ScheduleRow>> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType)
        {
            throw InvalidForm();
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(ct);
        }
        catch (InvalidDataException)
        {
            throw InvalidForm();
        }

        if (form.Count != 0 || form.Files.Count != 1 || form.Files["file"] is not { } file)
        {
            throw InvalidForm();
        }

        if (file.Length > MaxBytes)
        {
            throw Invalid(InvalidScheduleFileReason.FileTooLarge);
        }

        if (
            !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            || file.ContentType
                is not (
                    ""
                    or "application/octet-stream"
                    or "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                )
        )
        {
            throw Invalid(InvalidScheduleFileReason.UnsupportedFileType);
        }

        await using var stream = file.OpenReadStream();
        return await ParseAsync(stream, ct);
    }

    private static InputValidationException InvalidForm() =>
        new([
            new(
                ["body", "file"],
                "value_error",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
        ]);

    public static async Task<List<ScheduleRow>> ParseAsync(Stream stream, CancellationToken ct)
    {
        var result = new List<ScheduleRow>();
        var numbers = new HashSet<int>();
        Dictionary<string, string>? header = null;
        var rows = await XlsxReader.ReadAsync(stream, ct);
        foreach (var (index, cells) in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (header is null)
            {
                header = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (key, value) in cells)
                {
                    if (value is string name)
                    {
                        header.TryAdd(name, key);
                    }
                }

                var missing = Columns.Where(name => !header.ContainsKey(name)).ToArray();
                if (missing.Length > 0)
                {
                    throw Invalid(InvalidScheduleFileReason.MissingColumns, columns: missing);
                }

                continue;
            }

            var row = Columns.ToDictionary(
                name => name,
                name => cells.GetValueOrDefault(header[name]),
                StringComparer.Ordinal
            );
            result.Add(ParseRow(index, row, numbers));
        }

        if (result.Count == 0)
        {
            throw Invalid(InvalidScheduleFileReason.EmptyFile);
        }

        return result;
    }

    private static ScheduleRow ParseRow(
        int index,
        Dictionary<string, object?> row,
        HashSet<int> numbers
    )
    {
        string? ReadText(string column, bool optional = false)
        {
            if (optional && IsBlank(row[column]))
            {
                return null;
            }

            if (row[column] is not string text || string.IsNullOrWhiteSpace(text))
            {
                throw Invalid(InvalidScheduleFileReason.EmptyCell, index, column);
            }

            return text.Trim();
        }

        int ReadInteger(string column)
        {
            if (row[column] is null)
            {
                throw Invalid(InvalidScheduleFileReason.EmptyCell, index, column);
            }

            if (
                row[column] is not decimal number
                || number != decimal.Truncate(number)
                || number is < int.MinValue or > int.MaxValue
            )
            {
                throw Invalid(InvalidScheduleFileReason.InvalidNumber, index, column);
            }

            return (int)number;
        }

        var type = ReadText("type", optional: true)?.ToLowerInvariant();
        if (type == "block")
        {
            foreach (var column in EventColumns)
            {
                if (!IsBlank(row[column]))
                {
                    throw Invalid(InvalidScheduleFileReason.BlockRowWithEventData, index, column);
                }
            }

            return new ScheduleRow(ScheduleEntryType.BlockStart, ReadText("title")!);
        }

        if (type is not (null or "event"))
        {
            throw Invalid(InvalidScheduleFileReason.InvalidType, index, "type");
        }

        int? number = row["number"] is null ? null : ReadInteger("number");
        if (number.HasValue && !numbers.Add(number.Value))
        {
            throw Invalid(InvalidScheduleFileReason.DuplicateNumber, index, number: number);
        }

        var duration = ReadInteger("duration_seconds");
        if (duration <= 0)
        {
            throw Invalid(InvalidScheduleFileReason.DurationNotPositive, index, "duration_seconds");
        }

        return new ScheduleRow(
            ScheduleEntryType.Event,
            ReadText("title")!,
            number,
            duration,
            ReadText("nomination_title", optional: true)
        );
    }

    private static bool IsBlank(object? value) =>
        value is null || (value is string text && string.IsNullOrWhiteSpace(text));

    internal static ConstraintViolationException Invalid(
        InvalidScheduleFileReason reason,
        int? row = null,
        string? column = null,
        int? number = null,
        string[]? columns = null
    )
    {
        var details = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["reason"] = reason,
        };
        if (row.HasValue)
        {
            details["row"] = row;
        }

        if (column != null)
        {
            details["column"] = column;
        }

        if (number.HasValue)
        {
            details["number"] = number;
        }

        if (columns != null)
        {
            details["columns"] = columns;
        }

        return new ConstraintViolationException(ErrorCodes.InvalidScheduleFile, details);
    }
}
