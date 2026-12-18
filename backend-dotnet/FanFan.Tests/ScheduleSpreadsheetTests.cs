using System.IO.Compression;
using System.Xml.Linq;
using FanFan.Api.Common;
using FanFan.Api.Features.Schedule;
using Xunit;

namespace FanFan.Tests;

public sealed class ScheduleSpreadsheetTests
{
    [Theory]
    [InlineData("D4", "1.5", null, InvalidScheduleFileReason.InvalidNumber, "duration_seconds")]
    [InlineData("D4", "0", null, InvalidScheduleFileReason.DurationNotPositive, "duration_seconds")]
    [InlineData("B4", "1", "b", InvalidScheduleFileReason.InvalidNumber, "number")]
    [InlineData("B4", "1", "str", InvalidScheduleFileReason.InvalidNumber, "number")]
    [InlineData("C4", " ", "str", InvalidScheduleFileReason.EmptyCell, "title")]
    [InlineData("A3", "unknown", "str", InvalidScheduleFileReason.InvalidType, "type")]
    [InlineData("A4", "block", "str", InvalidScheduleFileReason.BlockRowWithEventData, "number")]
    public async Task BadCellsKeepExcelRowAndColumn(string address, string value, string? type,
        InvalidScheduleFileReason reason, string column)
    {
        await using var sheet = await ModifyCellAsync(address, value, type);
        var exception = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None));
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
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None));
        Assert.Equal(InvalidScheduleFileReason.DuplicateNumber, exception.Extensions["reason"]);
        Assert.Equal(5, exception.Extensions["row"]);
        Assert.Equal(1, exception.Extensions["number"]);
    }

    [Fact]
    public async Task MissingHeaderNamesTheColumn()
    {
        await using var sheet = await ModifyCellAsync("D1", "duration", "str");
        var exception = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ScheduleSpreadsheet.ParseAsync(sheet, CancellationToken.None));
        Assert.Equal(InvalidScheduleFileReason.MissingColumns, exception.Extensions["reason"]);
        Assert.Equal("duration_seconds", Assert.Single(Assert.IsType<string[]>(exception.Extensions["columns"])));
    }

    private static async Task<MemoryStream> ModifyCellAsync(string address, string value, string? type)
    {
        var stream = new MemoryStream();
        await using var template = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "schedule-template.xlsx"));
        await template.CopyToAsync(stream);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            await using var sheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var xml = await XElement.LoadAsync(sheet, LoadOptions.None, CancellationToken.None);
            XNamespace ns = xml.Name.Namespace;
            var row = xml.Descendants(ns + "row").Single(e => (string?)e.Attribute("r") == address[1..]);
            var cell = row.Elements(ns + "c").SingleOrDefault(e => (string?)e.Attribute("r") == address);
            if (cell is null)
            {
                cell = new XElement(ns + "c", new XAttribute("r", address));
                row.Add(cell);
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
