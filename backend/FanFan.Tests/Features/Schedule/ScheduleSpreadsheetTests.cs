using System.IO.Compression;
using System.Xml.Linq;
using FanFan.Api.Common;
using FanFan.Api.Features.Schedule;
using Xunit;

namespace FanFan.Tests;

public sealed class ScheduleSpreadsheetTests
{
    [Theory]
    [InlineData(
        "D4",
        "45.0000000000000001",
        null,
        InvalidScheduleFileReason.InvalidNumber,
        "duration_seconds"
    )]
    [InlineData("D4", "1.5", null, InvalidScheduleFileReason.InvalidNumber, "duration_seconds")]
    [InlineData("D4", "0", null, InvalidScheduleFileReason.DurationNotPositive, "duration_seconds")]
    [InlineData("B4", "1", "b", InvalidScheduleFileReason.InvalidNumber, "number")]
    [InlineData("B4", "1", "str", InvalidScheduleFileReason.InvalidNumber, "number")]
    [InlineData("C4", " ", "str", InvalidScheduleFileReason.EmptyCell, "title")]
    [InlineData("A3", "unknown", "str", InvalidScheduleFileReason.InvalidType, "type")]
    [InlineData("A4", "block", "str", InvalidScheduleFileReason.BlockRowWithEventData, "number")]
    public async Task BadCellsKeepExcelRowAndColumn(
        string address,
        string value,
        string? type,
        InvalidScheduleFileReason reason,
        string column
    )
    {
        await using var sheet = await ModifyCellAsync(address, value, type);
        var exception = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None)
        );
        Assert.Equal("INVALID_SCHEDULE_FILE", exception.Code);
        Assert.Equal(reason, exception.Extensions["reason"]);
        Assert.Equal(column, exception.Extensions["column"]);
        Assert.Equal(address[1] - '0', exception.Extensions["row"]);
    }

    [Fact]
    public async Task DuplicateNumberReportsTheSecondOccurrence()
    {
        await using var sheet = await ModifyCellAsync("B5", "1.0", null);
        var exception = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None)
        );
        Assert.Equal(InvalidScheduleFileReason.DuplicateNumber, exception.Extensions["reason"]);
        Assert.Equal(5, exception.Extensions["row"]);
        Assert.Equal(1, exception.Extensions["number"]);
    }

    [Fact]
    public async Task MissingHeaderNamesTheColumn()
    {
        await using var sheet = await ModifyCellAsync("D1", "duration", "str");
        var exception = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None)
        );
        Assert.Equal(InvalidScheduleFileReason.MissingColumns, exception.Extensions["reason"]);
        Assert.Equal(
            "duration_seconds",
            Assert.Single(Assert.IsType<string[]>(exception.Extensions["columns"]))
        );
    }

    [Theory]
    [InlineData("D4", 14, null, "duration_seconds")]
    [InlineData("B4", 20, null, "number")]
    [InlineData("B4", 164, "yyyy-mm-dd", "number")]
    [InlineData("D4", 165, "[h]", "duration_seconds")]
    public async Task DateSerialsKeepExcelRowAndColumn(
        string address,
        int formatId,
        string? code,
        string column
    )
    {
        await using var sheet = await ModifyCellAsync(address, "45678", "n", formatId, code);
        var exception = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None)
        );
        Assert.Equal("INVALID_SCHEDULE_FILE", exception.Code);
        Assert.Equal(InvalidScheduleFileReason.InvalidNumber, exception.Extensions["reason"]);
        Assert.Equal(column, exception.Extensions["column"]);
        Assert.Equal(4, exception.Extensions["row"]);
    }

    [Theory]
    [InlineData("[Red]0 \"seconds\"")]
    [InlineData(@"0\s")]
    [InlineData("0.00E+00")]
    public async Task NumericFormatsStillAcceptWholeNumbers(string code)
    {
        await using var sheet = await ModifyCellAsync("D4", "45", null, 164, code);
        var rows = await ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None);
        Assert.Equal(45, rows[2].DurationSeconds);
    }

    [Fact]
    public async Task ExpandedWorksheetLimitAppliesBeforeReadingCells()
    {
        await using var sheet = await ModifyCellAsync(
            "C4",
            new string('a', 8 * 1024 * 1024),
            "str"
        );
        var exception = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None)
        );
        Assert.Equal(InvalidScheduleFileReason.UnreadableFile, exception.Extensions["reason"]);
    }

    [Fact]
    public async Task CancelledReadLeavesInputOpen()
    {
        await using var sheet = await ModifyCellAsync("D4", "45", null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, new CancellationToken(canceled: true))
        );
        Assert.True(sheet.CanRead);
    }

    private static async Task<MemoryStream> ModifyCellAsync(
        string address,
        string value,
        string? type,
        int? formatId = null,
        string? code = null
    )
    {
        var stream = new MemoryStream();
        await using var template = File.OpenRead(
            Path.Combine(AppContext.BaseDirectory, "schedule-template.xlsx")
        );
        await template.CopyToAsync(stream);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            await using var sheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var xml = await XElement.LoadAsync(sheet, LoadOptions.None, CancellationToken.None);
            XNamespace ns = xml.Name.Namespace;
            var row = xml.Descendants(ns + "row")
                .Single(e => (string?)e.Attribute("r") == address[1..]);
            var cell = row.Elements(ns + "c")
                .SingleOrDefault(e => (string?)e.Attribute("r") == address);
            if (cell is null)
            {
                cell = new XElement(ns + "c", new XAttribute("r", address));
                row.Add(cell);
            }

            if (formatId.HasValue)
            {
                await using var styles = archive.GetEntry("xl/styles.xml")!.Open();
                var root = await XElement.LoadAsync(
                    styles,
                    LoadOptions.None,
                    CancellationToken.None
                );
                if (code != null)
                {
                    root.AddFirst(
                        new XElement(
                            ns + "numFmts",
                            new XAttribute("count", 1),
                            new XElement(
                                ns + "numFmt",
                                new XAttribute("numFmtId", formatId.Value),
                                new XAttribute("formatCode", code)
                            )
                        )
                    );
                }

                var formats = root.Element(ns + "cellXfs")!;
                var index = formats.Elements().Count();
                formats.Add(
                    new XElement(
                        ns + "xf",
                        new XAttribute("numFmtId", formatId.Value),
                        new XAttribute("applyNumberFormat", 1)
                    )
                );
                formats.SetAttributeValue("count", index + 1);
                cell.SetAttributeValue("s", index);
                styles.SetLength(0);
                styles.Position = 0;
                await root.SaveAsync(styles, SaveOptions.None, CancellationToken.None);
            }

            cell.SetAttributeValue("t", type);
            cell.SetElementValue(ns + "v", value);
            sheet.SetLength(0);
            sheet.Position = 0;
            await xml.SaveAsync(sheet, SaveOptions.None, CancellationToken.None);
        }

        stream.Position = 0;
        return stream;
    }
}
