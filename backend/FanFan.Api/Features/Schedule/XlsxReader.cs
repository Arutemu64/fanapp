using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ExcelDataReader;
using ExcelDataReader.Exceptions;

namespace FanFan.Api.Features.Schedule;

internal static class XlsxReader
{
    private const int MaxExcelRow = 1_048_576;
    private const int MaxExcelColumn = 16_384;
    private static readonly char[] Digits = "0123456789".ToCharArray();
    private static readonly XNamespace Sheet =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Relations =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    static XlsxReader()
    {
        // ExcelDataReader initializes its fallback encoding even for OOXML.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    internal sealed record Row(int Index, Dictionary<string, object> Cells);

    public static async Task<List<Row>> ReadAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            var data = await ReadBoundedSheetAsync(stream, ct);
            stream.Position = 0;
            using var reader = ExcelReaderFactory.CreateOpenXmlReader(
                stream,
                new ExcelReaderConfiguration { LeaveOpen = true, SinglePassMode = true }
            );
            return ReadRows(reader, data, ct);
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or InvalidDataException
                        or XmlException
                        or FormatException
                        or OverflowException
                        or NotSupportedException
                        or ArgumentException
                        or ExcelReaderException
                        or IndexOutOfRangeException
            )
        {
            throw ScheduleSpreadsheet.Invalid(InvalidScheduleFileReason.UnreadableFile);
        }
    }

    private static List<Row> ReadRows(IExcelDataReader reader, XElement data, CancellationToken ct)
    {
        var rows = new List<Row>();
        var index = 0;
        foreach (var row in data.Elements(Sheet + "row"))
        {
            ct.ThrowIfCancellationRequested();
            index = (int?)row.Attribute("r") ?? (index + 1);
            if (index <= reader.Depth + 1 || index > MaxExcelRow)
            {
                throw new InvalidDataException();
            }
            var cells = row.Elements(Sheet + "c")
                .Select(cell =>
                {
                    var address = (string?)cell.Attribute("r") ?? throw new InvalidDataException();
                    var key = address.TrimEnd(Digits);
                    return (Cell: cell, Key: key, Ordinal: ColumnIndex(key));
                })
                .ToArray();
            while (reader.Depth + 1 < index)
            {
                ct.ThrowIfCancellationRequested();
                if (!reader.Read())
                {
                    throw new InvalidDataException();
                }
            }
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (cell, key, ordinal) in cells)
            {
                var value = ReadCell(reader, cell, ordinal);
                if (value is not (null or ""))
                {
                    values[key] = value;
                }
            }

            if (values.Count > 0)
            {
                rows.Add(new Row(index, values));
            }
        }

        return rows;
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

    // ExcelDataReader exposes numbers as doubles. Keep the bounded source XML
    // so a fractional value rounded to a whole double cannot pass validation.
    private static async Task<XElement> ReadBoundedSheetAsync(Stream stream, CancellationToken ct)
    {
        await using var archive = await ZipArchive.CreateAsync(
            stream,
            ZipArchiveMode.Read,
            leaveOpen: true,
            entryNameEncoding: null,
            cancellationToken: ct
        );
        if (archive.GetEntry("_rels/.rels") is not null)
        {
            var root = await ReadPartAsync(archive, "_rels/.rels", ct);
            if (
                root.Elements()
                    .Any(link =>
                        IsPart(link, "officeDocument")
                        && (string?)link.Attribute("Target")
                            is not ("xl/workbook.xml" or "/xl/workbook.xml")
                    )
            )
            {
                throw new InvalidDataException();
            }
        }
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

        foreach (
            var link in links
                .Elements()
                .Where(link => IsPart(link, "styles") || IsPart(link, "sharedStrings"))
        )
        {
            var part = (string?)link.Attribute("Target") ?? throw new InvalidDataException();
            await ReadPartAsync(archive, part.StartsWith('/') ? part[1..] : "xl/" + part, ct);
        }
        var sheet = await ReadPartAsync(archive, path, ct);
        return sheet.Element(Sheet + "sheetData") ?? throw new InvalidDataException();
    }

    private static bool IsPart(XElement link, string name) =>
        ((string?)link.Attribute("Type"))?.EndsWith("/" + name, StringComparison.Ordinal) == true;

    private static int ColumnIndex(string column)
    {
        var ordinal = 0;
        foreach (var letter in column)
        {
            if (letter is < 'A' or > 'Z')
            {
                throw new InvalidDataException();
            }
            ordinal = checked((ordinal * 26) + letter - 'A' + 1);
        }

        // Validate the column before Read allocates its cell buffer.
        return ordinal is >= 1 and <= MaxExcelColumn
            ? ordinal - 1
            : throw new InvalidDataException();
    }

    private static object? ReadCell(IExcelDataReader reader, XElement cell, int ordinal)
    {
        var value = reader.GetValue(ordinal);
        if (value is double && cell.Element(Sheet + "v") is { } raw)
        {
            return decimal.Parse(raw.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        return reader.GetCellError(ordinal) is null ? value : false;
    }
}
