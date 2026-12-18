using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace FanFan.Api.Features.Schedule;

internal static class XlsxReader
{
    private static readonly char[] Digits = "0123456789".ToCharArray();
    private static readonly XNamespace Sheet =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Relations =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    internal sealed record Row(int Index, Dictionary<string, object> Cells);

    public static async Task<List<Row>> ReadAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            await using var archive = await ZipArchive.CreateAsync(
                stream,
                ZipArchiveMode.Read,
                leaveOpen: true,
                entryNameEncoding: null,
                cancellationToken: ct
            );
            var workbook = await ReadPartAsync(archive, "xl/workbook.xml", ct);
            var id = workbook
                .Descendants(Sheet + "sheet")
                .FirstOrDefault()
                ?.Attribute(Relations + "id")
                ?.Value
                ?? throw new InvalidDataException();
            var links = await ReadPartAsync(archive, "xl/_rels/workbook.xml.rels", ct);
            var target = links
                .Elements()
                .FirstOrDefault(e => (string?)e.Attribute("Id") == id)
                ?.Attribute("Target")
                ?.Value
                ?? throw new InvalidDataException();
            var path = target.StartsWith('/') ? target[1..] : "xl/" + target;

            string[] strings = [];
            if (archive.GetEntry("xl/sharedStrings.xml") != null)
            {
                var shared = await ReadPartAsync(archive, "xl/sharedStrings.xml", ct);
                strings = shared.Elements(Sheet + "si").Select(ReadText).ToArray();
            }

            var dateStyles = await ReadDateStylesAsync(archive, ct);
            var sheet = await ReadPartAsync(archive, path, ct);
            var data = sheet.Element(Sheet + "sheetData") ?? throw new InvalidDataException();
            var rows = new List<Row>();
            var index = 0;
            foreach (var row in data.Elements(Sheet + "row"))
            {
                ct.ThrowIfCancellationRequested();
                index = (int?)row.Attribute("r") ?? index + 1;
                var cells = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var cell in row.Elements(Sheet + "c"))
                {
                    var address = (string?)cell.Attribute("r") ?? throw new InvalidDataException();
                    var key = address.TrimEnd(Digits);
                    var value = ReadCell(cell, strings, dateStyles);
                    if (value is not (null or ""))
                    {
                        cells[key] = value;
                    }
                }

                if (cells.Count > 0)
                {
                    rows.Add(new Row(index, cells));
                }
            }

            return rows;
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or InvalidDataException
                        or XmlException
                        or FormatException
                        or OverflowException
                        or NotSupportedException
                        or ArgumentOutOfRangeException
            )
        {
            throw ScheduleSpreadsheet.Invalid(InvalidScheduleFileReason.UnreadableFile);
        }
    }

    private static async Task<XElement> ReadPartAsync(
        ZipArchive archive,
        string path,
        CancellationToken ct
    )
    {
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException();
        // Limit expanded XML independently of the compressed upload size.
        await using var stream = await entry.OpenAsync(ct);
        using var reader = XmlReader.Create(
            stream,
            new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 8 * 1024 * 1024,
            }
        );
        return await XElement.LoadAsync(reader, LoadOptions.PreserveWhitespace, ct);
    }

    private static string ReadText(XElement element) =>
        string.Concat(element.Descendants(Sheet + "t").Select(t => t.Value));

    private static async Task<bool[]> ReadDateStylesAsync(ZipArchive archive, CancellationToken ct)
    {
        const string path = "xl/styles.xml";
        if (archive.GetEntry(path) is null)
        {
            return [];
        }

        var styles = await ReadPartAsync(archive, path, ct);
        var custom = new Dictionary<int, bool>();
        foreach (var format in styles.Element(Sheet + "numFmts")?.Elements(Sheet + "numFmt") ?? [])
        {
            var id = (int?)format.Attribute("numFmtId") ?? throw new InvalidDataException();
            custom[id] = IsDateFormat(
                (string?)format.Attribute("formatCode") ?? throw new InvalidDataException()
            );
        }

        // A cell's s attribute indexes cellXfs, not the number format table.
        var result = new List<bool>();
        foreach (var style in styles.Element(Sheet + "cellXfs")?.Elements(Sheet + "xf") ?? [])
        {
            var id = (int?)style.Attribute("numFmtId") ?? 0;
            // ECMA-376 §18.8.30, including locale-specific date and time formats.
            var builtIn =
                id is >= 14 and <= 22 or >= 27 and <= 36 or >= 45 and <= 47 or >= 50 and <= 58;
            result.Add(custom.GetValueOrDefault(id, builtIn));
        }

        return result.ToArray();
    }

    private static bool IsDateFormat(string code)
    {
        // Follow Calamine's first format section. Quoted units and color names are literals.
        for (var i = 0; i < code.Length; i++)
        {
            switch (char.ToLowerInvariant(code[i]))
            {
                case ';':
                    return false;
                case '\\' or '_' or '*':
                    i++;
                    break;
                case '"':
                    i = code.IndexOf('"', i + 1);
                    if (i < 0)
                    {
                        return false;
                    }

                    break;
                case '[':
                    var end = code.IndexOf(']', i + 1);
                    if (end < 0)
                    {
                        return false;
                    }

                    var token = code[(i + 1)..end].ToLowerInvariant();
                    if (token is "h" or "hh" or "m" or "mm" or "s" or "ss")
                    {
                        return true;
                    }

                    i = end;
                    break;
                case 'g'
                    when code.AsSpan(i).StartsWith("General", StringComparison.OrdinalIgnoreCase):
                    i += "General".Length - 1;
                    break;
                case 'e' when i + 1 < code.Length && code[i + 1] is '+' or '-':
                    break;
                case 'y' or 'm' or 'd' or 'h' or 's' or 'b' or 'e' or 'g':
                    return true;
                case 'a'
                    when code.AsSpan(i).StartsWith("A/P", StringComparison.OrdinalIgnoreCase)
                        || code.AsSpan(i).StartsWith("aaa", StringComparison.OrdinalIgnoreCase):
                    return true;
            }
        }

        return false;
    }

    private static object? ReadCell(XElement cell, string[] strings, bool[] dateStyles)
    {
        var type = (string?)cell.Attribute("t");
        if (type == "inlineStr")
        {
            return ReadText(cell);
        }

        var raw = cell.Element(Sheet + "v")?.Value;
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        switch (type)
        {
            case "s":
                var index = int.Parse(raw, CultureInfo.InvariantCulture);
                return index >= 0 && index < strings.Length
                    ? strings[index]
                    : throw new InvalidDataException();
            case "str":
                return raw;
            case null:
            case "n":
                var style = (int?)cell.Attribute("s") ?? 0;
                if (style >= 0 && style < dateStyles.Length && dateStyles[style])
                {
                    return false;
                }

                return decimal.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
            default:
                // A boolean, date or error is neither a numeric cell nor a label.
                return false;
        }
    }
}
