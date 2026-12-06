using System.Globalization;
using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class RegularPaymentsServiceTests
{
    private const string Auto = SheetLayout.AutomaticPaymentColor;
    private const string Manual = SheetLayout.ManualPaymentColor;
    private const string Sheet = "XII 2026";

    private static readonly FixedClock December2026 = new(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(1)));

    /// <summary>An in-memory sheet: columns G to J by (column, row).</summary>
    private sealed class FakeSheet : IRegularPaymentsSheet
    {
        public Dictionary<(int Column, int Row), SheetCell> Cells { get; } = new();
        public List<(string Sheet, int Column, int Row, decimal Amount)> Writes { get; } = [];
        public string? ExistingSheet { get; set; } = Sheet;
        public bool DenyAccess { get; set; }
        public bool FailReads { get; set; }
        public bool FailWriteBeforeStoring { get; set; }
        public bool FailWriteAfterStoring { get; set; }
        public bool FailReadsAfterWrite { get; set; }
        private int _writeAttempts;

        public FakeSheet()
        {
            Cells[(SheetLayout.School, 1)] = new SheetCell("=SUM(H4:H97)", "0,00 zł", SheetLayout.NoColor);
            Cells[(SheetLayout.Regular, 1)] = new SheetCell("=SUM(J4:J97)", "0,00 zł", SheetLayout.NoColor);
        }

        public void Add(int amountColumn, int row, string name, string background, string entered = "")
        {
            Cells[(amountColumn - 1, row)] = new SheetCell(name, name, SheetLayout.NoColor);
            Cells[(amountColumn, row)] = new SheetCell(entered, entered.Length > 0 ? entered + " zł" : "", background);
        }

        public Task<IReadOnlyList<IReadOnlyList<SheetCell>>> ReadColumnsAsync(string sheetName, int firstColumn, int lastColumn, CancellationToken ct)
        {
            Check(sheetName);
            if (FailReads || (FailReadsAfterWrite && _writeAttempts > 0))
            {
                throw new SheetUnavailableException(new IOException("no network"));
            }

            var lastRow = Cells.Keys.Max(key => key.Row);
            var rows = new List<IReadOnlyList<SheetCell>>();
            for (var row = 1; row <= lastRow; row++)
            {
                rows.Add(Enumerable.Range(firstColumn, lastColumn - firstColumn + 1)
                    .Select(column => Cells.GetValueOrDefault((column, row), SheetCell.Empty))
                    .ToList());
            }

            return Task.FromResult<IReadOnlyList<IReadOnlyList<SheetCell>>>(rows);
        }

        public Task WriteAmountAsync(string sheetName, int column, int row, decimal amount, CancellationToken ct)
        {
            _writeAttempts++;
            Check(sheetName);
            if (FailWriteBeforeStoring)
            {
                throw new SheetUnavailableException(new IOException("no network"));
            }

            var text = amount.ToString(CultureInfo.InvariantCulture);
            Cells[(column, row)] = Cells[(column, row)] with { Entered = text, Shown = text + " zł" };
            Writes.Add((sheetName, column, row, amount));
            if (FailWriteAfterStoring)
            {
                throw new SheetUnavailableException(new IOException("connection dropped"));
            }

            return Task.CompletedTask;
        }

        private void Check(string sheetName)
        {
            if (DenyAccess)
            {
                throw new SheetAccessDeniedException(new InvalidOperationException("denied"));
            }

            if (sheetName != ExistingSheet)
            {
                throw new SheetNotFoundException(sheetName);
            }
        }
    }

    private static FakeSheet December()
    {
        var sheet = new FakeSheet();
        sheet.Add(SheetLayout.School, 4, "kieszonkowe - Franek", Auto, "100");
        sheet.Add(SheetLayout.School, 7, "czesne Stasia", Manual);
        sheet.Add(SheetLayout.School, 8, "wycieczka", SheetLayout.NoColor, "60");
        sheet.Add(SheetLayout.Regular, 4, "rata", Manual);
        sheet.Add(SheetLayout.Regular, 6, "prąd (co 2 mies.)", Manual, "0");
        sheet.Add(SheetLayout.Regular, 9, "telefony", Auto, "=20.04*4");
        return sheet;
    }

    private static RegularPaymentsService Service(FakeSheet sheet) => new(sheet, December2026);

    private static async Task<RegularPayment> Find(FakeSheet sheet, string name)
        => (await Service(sheet).GetAsync(CancellationToken.None)).Payments.Single(payment => payment.Name == name);

    [Fact]
    public async Task Get_ListsColoredRowsOnly_SchoolFirst()
    {
        var result = await Service(December()).GetAsync(CancellationToken.None);

        Assert.Equal(RegularPaymentsStatus.Ok, result.Status);
        Assert.Equal(Sheet, result.SheetName);
        Assert.Equal(
            ["kieszonkowe - Franek", "czesne Stasia", "rata", "prąd (co 2 mies.)", "telefony"],
            result.Payments.Select(payment => payment.Name));
        Assert.Equal(["czesne Stasia", "rata"], result.Unpaid.Select(payment => payment.Name));
    }

    [Fact]
    public async Task Get_DescribesEachPayment()
    {
        var sheet = December();

        var auto = await Find(sheet, "kieszonkowe - Franek");
        Assert.Equal(new RegularPayment("kieszonkowe - Franek", SheetLayout.School, 4, true, true, "100 zł", Auto), auto);

        var manual = await Find(sheet, "rata");
        Assert.Equal(new RegularPayment("rata", SheetLayout.Regular, 4, false, false, "", Manual), manual);
    }

    [Fact]
    public async Task Get_ZeroAndFormula_CountAsPaid()
    {
        var sheet = December();

        Assert.True((await Find(sheet, "prąd (co 2 mies.)")).Paid);
        Assert.True((await Find(sheet, "telefony")).Paid);
    }

    [Fact]
    public async Task Get_PaymentWithNoDescription_IsNamedByItsCell()
    {
        var sheet = December();
        sheet.Cells[(SheetLayout.Regular, 12)] = new SheetCell("", "", Manual);

        var result = await Service(sheet).GetAsync(CancellationToken.None);

        Assert.Contains(result.Payments, payment => payment.Name == "J12");
    }

    [Fact]
    public async Task Get_RowsBelowTheTotal_AreLeftOut()
    {
        var sheet = December();
        sheet.Add(SheetLayout.Regular, 98, "below", Manual);

        var result = await Service(sheet).GetAsync(CancellationToken.None);

        Assert.DoesNotContain(result.Payments, payment => payment.Name == "below");
    }

    [Fact]
    public async Task Get_UnexpectedTotal_NamesTheCell()
    {
        var sheet = December();
        sheet.Cells[(SheetLayout.Regular, 1)] = new SheetCell("123", "123", SheetLayout.NoColor);

        var result = await Service(sheet).GetAsync(CancellationToken.None);

        Assert.Equal(RegularPaymentsStatus.TotalFormulaUnexpected, result.Status);
        Assert.Equal("J1", result.Cell);
        Assert.Empty(result.Payments);
    }

    [Fact]
    public async Task Get_SheetMissing()
    {
        var sheet = December();
        sheet.ExistingSheet = "XI 2026";

        var result = await Service(sheet).GetAsync(CancellationToken.None);

        Assert.Equal(RegularPaymentsStatus.SheetMissing, result.Status);
    }

    [Fact]
    public async Task Get_NoAccess_And_NoNetwork()
    {
        var denied = December();
        denied.DenyAccess = true;
        Assert.Equal(RegularPaymentsStatus.NoAccess, (await Service(denied).GetAsync(CancellationToken.None)).Status);

        var offline = December();
        offline.FailReads = true;
        Assert.Equal(RegularPaymentsStatus.Failed, (await Service(offline).GetAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task SameAs_TellsWhetherAnythingChanged()
    {
        var sheet = December();
        var first = await Service(sheet).GetAsync(CancellationToken.None);
        var second = await Service(sheet).GetAsync(CancellationToken.None);
        Assert.True(first.SameAs(second));

        sheet.Add(SheetLayout.Regular, 4, "rata", Manual, "4386.7");
        var third = await Service(sheet).GetAsync(CancellationToken.None);
        Assert.False(first.SameAs(third));
        Assert.False(first.SameAs(null));
    }

    [Theory]
    [InlineData("4386,70", "4386.70")]
    [InlineData("67", "67")]
    [InlineData("0", "0")]
    public async Task Pay_WritesTheAmountIntoTheCell(string typed, string expected)
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");

        var result = await Service(sheet).PayAsync(Sheet, payment, typed, CancellationToken.None);

        Assert.Equal(PayStatus.Saved, result.Status);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), result.Amount);
        Assert.Equal([(Sheet, SheetLayout.Regular, 4, decimal.Parse(expected, CultureInfo.InvariantCulture))], sheet.Writes);
        Assert.True((await Find(sheet, "rata")).Paid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1,234")]
    public async Task Pay_InvalidAmount_WritesNothing(string typed)
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");

        var result = await Service(sheet).PayAsync(Sheet, payment, typed, CancellationToken.None);

        Assert.Equal(PayStatus.InvalidAmount, result.Status);
        Assert.Empty(sheet.Writes);
    }

    [Fact]
    public async Task Pay_CellFilledInTheMeantime_WritesNothing()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.Add(SheetLayout.Regular, 4, "rata", Manual, "4386.7");

        var result = await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.Changed, result.Status);
        Assert.Empty(sheet.Writes);
    }

    [Fact]
    public async Task Pay_RowHoldsAnotherPaymentNow_WritesNothing()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.Add(SheetLayout.Regular, 4, "czynsz", Manual);

        var result = await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.Changed, result.Status);
        Assert.Empty(sheet.Writes);
    }

    [Fact]
    public async Task Pay_CellLostItsColor_WritesNothing()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.Add(SheetLayout.Regular, 4, "rata", SheetLayout.NoColor);

        var result = await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.Changed, result.Status);
        Assert.Empty(sheet.Writes);
    }

    [Fact]
    public async Task Pay_UsesTheSheetThePaymentCameFrom()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.ExistingSheet = "I 2027";

        var result = await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.SheetMissing, result.Status);
        Assert.Empty(sheet.Writes);
    }

    [Fact]
    public async Task Get_ReadsTheSheetThatIsAskedFor()
    {
        var sheet = December();
        sheet.ExistingSheet = "XI 2026";

        var result = await Service(sheet).GetAsync("XI 2026", CancellationToken.None);

        Assert.Equal(RegularPaymentsStatus.Ok, result.Status);
        Assert.Equal("XI 2026", result.SheetName);
        Assert.Equal(5, result.Payments.Count);
    }

    [Fact]
    public async Task Pay_SheetOfAnotherMonth_WritesNothing()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.ExistingSheet = "XI 2026";

        var result = await Service(sheet).PayAsync("XI 2026", payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.NotCurrentMonth, result.Status);
        Assert.Empty(sheet.Writes);
    }

    [Fact]
    public async Task Pay_NoAccess_And_NoNetwork_WriteNothing()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");

        sheet.DenyAccess = true;
        Assert.Equal(PayStatus.NoAccess, (await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None)).Status);
        sheet.DenyAccess = false;

        sheet.FailReads = true;
        Assert.Equal(PayStatus.Failed, (await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None)).Status);
        Assert.Empty(sheet.Writes);
    }

    [Fact]
    public async Task Pay_ConnectionDropsAfterWrite_CellHoldsAmount_ReportsSaved()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.FailWriteAfterStoring = true;

        var result = await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.Saved, result.Status);
    }

    [Fact]
    public async Task Pay_WriteFails_CellStillEmpty_ReportsFailed()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.FailWriteBeforeStoring = true;

        var result = await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Pay_WriteUnclear_AndCheckFails_ReportsUnknown()
    {
        var sheet = December();
        var payment = await Find(sheet, "rata");
        sheet.FailWriteAfterStoring = true;
        sheet.FailReadsAfterWrite = true;

        var result = await Service(sheet).PayAsync(Sheet, payment, "100", CancellationToken.None);

        Assert.Equal(PayStatus.Unknown, result.Status);
    }
}
