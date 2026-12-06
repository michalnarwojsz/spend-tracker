using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class MonthSheetsServiceTests
{
    private static readonly FixedClock December2026 = new(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(1)));

    private static MonthSheetsService Service(FakeMonthSheets sheets) => new(sheets, December2026);

    private static FakeMonthSheets SpreadsheetUpTo(params string[] months)
    {
        var sheets = new FakeMonthSheets();
        sheets.AddSheet("długi");
        foreach (var month in months)
        {
            sheets.AddMonth(month);
        }

        return sheets;
    }

    [Fact]
    public async Task Overview_CurrentSheetExists()
    {
        var sheets = SpreadsheetUpTo("XI 2026", "XII 2026");

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Equal(MonthOverviewStatus.Ok, overview.Status);
        Assert.Equal("XII 2026", overview.CurrentSheetName);
        Assert.Equal(FakeMonthSheets.IdOf("XII 2026"), overview.CurrentSheetId);
        Assert.Equal("XII 2026", overview.LatestSheetName);
        Assert.Equal("I 2027", overview.NextSheetName);
    }

    [Fact]
    public async Task Overview_CurrentSheetMissing_NextIsTheCurrentMonth()
    {
        var sheets = SpreadsheetUpTo("X 2026", "XI 2026");

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Equal(MonthOverviewStatus.Ok, overview.Status);
        Assert.Null(overview.CurrentSheetId);
        Assert.Equal("XI 2026", overview.LatestSheetName);
        Assert.Equal("XII 2026", overview.NextSheetName);
    }

    [Fact]
    public async Task Overview_LatestIsFoundByMonth_NotByPlace()
    {
        var sheets = new FakeMonthSheets();
        sheets.AddMonth("XII 2026");
        sheets.AddMonth("II 2026");
        sheets.AddSheet("XIII 2026");
        sheets.AddSheet("notes");

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Equal("XII 2026", overview.LatestSheetName);
        Assert.Equal("I 2027", overview.NextSheetName);
    }

    [Fact]
    public async Task Overview_ListsMonthSheets_OldestFirst_AndFindsNeighbours()
    {
        var sheets = new FakeMonthSheets();
        sheets.AddMonth("XII 2026");
        sheets.AddSheet("notes");
        sheets.AddMonth("IX 2026");
        sheets.AddMonth("XI 2026");

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Equal(["IX 2026", "XI 2026", "XII 2026"], overview.Months.Select(tab => tab.Name));
        Assert.Equal(FakeMonthSheets.IdOf("XI 2026"), overview.Find(new DateOnly(2026, 11, 1))?.SheetId);
        Assert.Null(overview.Find(new DateOnly(2026, 10, 1)));
        Assert.Equal("IX 2026", overview.Before(new DateOnly(2026, 11, 1))?.Name);
        Assert.Equal("IX 2026", overview.Before(new DateOnly(2026, 10, 1))?.Name);
        Assert.Null(overview.Before(new DateOnly(2026, 9, 1)));
        Assert.Equal("XII 2026", overview.After(new DateOnly(2026, 11, 1))?.Name);
        Assert.Null(overview.After(new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public async Task Overview_NoNetwork_HasNoMonths()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.FailReads = true;

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Empty(overview.Months);
    }

    [Fact]
    public async Task Overview_NoMonthSheets()
    {
        var sheets = new FakeMonthSheets();
        sheets.AddSheet("notes");

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Equal(MonthOverviewStatus.Ok, overview.Status);
        Assert.Null(overview.LatestSheetName);
        Assert.Null(overview.NextSheetName);
    }

    [Fact]
    public async Task Overview_NoNetwork_StillNamesTheCurrentSheet()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.FailReads = true;

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Equal(MonthOverviewStatus.Failed, overview.Status);
        Assert.Equal("XII 2026", overview.CurrentSheetName);
        Assert.Null(overview.CurrentSheetId);
    }

    [Fact]
    public async Task Overview_NoAccess()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.DenyAccess = true;

        var overview = await Service(sheets).GetOverviewAsync(CancellationToken.None);

        Assert.Equal(MonthOverviewStatus.NoAccess, overview.Status);
    }

    [Fact]
    public async Task Create_CopiesTheNewestSheet_AndClearsTheRightCells()
    {
        var sheets = SpreadsheetUpTo("X 2026", "XI 2026");
        var november = sheets.Sheets["XI 2026"];
        // School: three automatic payments, one manual, then extra payments with no color.
        november.Backgrounds[(SheetLayout.School, 4)] = SheetLayout.AutomaticPaymentColor;
        november.Backgrounds[(SheetLayout.School, 5)] = SheetLayout.AutomaticPaymentColor;
        november.Backgrounds[(SheetLayout.School, 6)] = SheetLayout.AutomaticPaymentColor;
        november.Backgrounds[(SheetLayout.School, 7)] = SheetLayout.ManualPaymentColor;
        // Regular: manual, manual, automatic, manual, and nothing below.
        november.Backgrounds[(SheetLayout.Regular, 4)] = SheetLayout.ManualPaymentColor;
        november.Backgrounds[(SheetLayout.Regular, 5)] = SheetLayout.ManualPaymentColor;
        november.Backgrounds[(SheetLayout.Regular, 6)] = SheetLayout.AutomaticPaymentColor;
        november.Backgrounds[(SheetLayout.Regular, 7)] = SheetLayout.ManualPaymentColor;

        var result = await Service(sheets).CreateNextAsync("XII 2026", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.Created, result.Status);
        Assert.Equal("XII 2026", result.NewSheetName);
        Assert.Equal("XI 2026", result.SourceSheetName);

        var copy = Assert.Single(sheets.Copies);
        Assert.Equal("XI 2026", copy.Source);
        Assert.Equal("XII 2026", copy.NewTitle);
        Assert.Equal(
            [
                new CellBlock(SheetLayout.Daily, SheetLayout.Daily, 4, 97),
                new CellBlock(SheetLayout.Fuel, SheetLayout.Fuel, 4, 97),
                new CellBlock(SheetLayout.ChessText, SheetLayout.Chess, 4, 97),
                new CellBlock(SheetLayout.OtherText, SheetLayout.Other, 4, 97),
                new CellBlock(SheetLayout.Income, SheetLayout.Income, 4, 17),
                new CellBlock(SheetLayout.School, SheetLayout.School, 7, 7),
                new CellBlock(SheetLayout.SchoolText, SheetLayout.School, 8, 97),
                new CellBlock(SheetLayout.Regular, SheetLayout.Regular, 4, 5),
                new CellBlock(SheetLayout.Regular, SheetLayout.Regular, 7, 7),
                new CellBlock(SheetLayout.RegularText, SheetLayout.Regular, 8, 97),
            ],
            copy.Blocks);
    }

    [Fact]
    public async Task Create_NewSheetGoesInFrontOfTheNewest()
    {
        var sheets = SpreadsheetUpTo("XI 2026", "XII 2026");

        await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        var tabs = await sheets.ListTabsAsync(CancellationToken.None);
        Assert.Equal(["I 2027", "XII 2026", "XI 2026", "długi"], tabs.Select(tab => tab.Title));
    }

    [Fact]
    public async Task Create_UsesTheRowsOfEachTotal()
    {
        var sheets = new FakeMonthSheets();
        sheets.AddMonth("VI 2026", lastRow: 99);

        await Service(sheets).CreateNextAsync("VII 2026", CancellationToken.None);

        var copy = Assert.Single(sheets.Copies);
        Assert.Contains(new CellBlock(SheetLayout.Daily, SheetLayout.Daily, 4, 99), copy.Blocks);
        Assert.Contains(new CellBlock(SheetLayout.SchoolText, SheetLayout.School, 4, 99), copy.Blocks);
        Assert.Contains(new CellBlock(SheetLayout.Income, SheetLayout.Income, 4, 17), copy.Blocks);
    }

    [Fact]
    public async Task Create_OtherNameThanAgreed_CreatesNothing()
    {
        var sheets = SpreadsheetUpTo("XI 2026", "XII 2026");

        var result = await Service(sheets).CreateNextAsync("XII 2026", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.Outdated, result.Status);
        Assert.Empty(sheets.Copies);
    }

    [Fact]
    public async Task Create_NoMonthSheets_CreatesNothing()
    {
        var sheets = new FakeMonthSheets();
        sheets.AddSheet("notes");

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.NoMonthSheets, result.Status);
        Assert.Empty(sheets.Copies);
    }

    [Theory]
    [InlineData(SheetLayout.Daily, "B1")]
    [InlineData(SheetLayout.Fuel, "E1")]
    [InlineData(SheetLayout.School, "H1")]
    [InlineData(SheetLayout.Regular, "J1")]
    [InlineData(SheetLayout.Chess, "L1")]
    [InlineData(SheetLayout.Other, "N1")]
    [InlineData(SheetLayout.Income, "T1")]
    public async Task Create_UnexpectedTotal_CreatesNothing_AndNamesTheCell(int column, string cell)
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.Sheets["XII 2026"].Totals[column] = "123";

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.TotalFormulaUnexpected, result.Status);
        Assert.Equal(cell, result.Cell);
        Assert.Equal("XII 2026", result.SourceSheetName);
        Assert.Empty(sheets.Copies);
    }

    [Fact]
    public async Task Create_UnknownColor_CreatesNothing_AndNamesTheCell()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.Sheets["XII 2026"].Backgrounds[(SheetLayout.Regular, 9)] = "#00ff00";

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.UnknownColor, result.Status);
        Assert.Equal("J9", result.Cell);
        Assert.Empty(sheets.Copies);
    }

    [Fact]
    public async Task Create_NoAccess()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.DenyAccess = true;

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.NoAccess, result.Status);
    }

    [Fact]
    public async Task Create_NoNetworkBeforeCopy()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.FailReads = true;

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.Failed, result.Status);
        Assert.Empty(sheets.Copies);
    }

    [Fact]
    public async Task Create_ConnectionDropsAfterCopy_SheetIsThere_ReportsCreated()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.FailCopyAfterStoring = true;

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.Created, result.Status);
    }

    [Fact]
    public async Task Create_CopyFails_SheetIsNotThere_ReportsFailed()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.FailCopyBeforeStoring = true;

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Create_CopyUnclear_AndCheckFails_ReportsUnknown()
    {
        var sheets = SpreadsheetUpTo("XII 2026");
        sheets.FailCopyAfterStoring = true;
        sheets.FailListAfterCopy = true;

        var result = await Service(sheets).CreateNextAsync("I 2027", CancellationToken.None);

        Assert.Equal(CreateMonthStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task Draft_ChangesNothing()
    {
        var sheets = SpreadsheetUpTo("XII 2026");

        var draft = await Service(sheets).DraftNextAsync(CancellationToken.None);

        Assert.Null(draft.Problem);
        Assert.Equal("I 2027", draft.NewSheetName);
        Assert.Equal("XII 2026", draft.Source?.Title);
        Assert.NotEmpty(draft.BlocksToClear!);
        Assert.Empty(sheets.Copies);
    }
}
