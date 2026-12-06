using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class AddSpendServiceTests
{
    private const string December = "XII 2026";
    private const int B = SheetLayout.Daily;

    private static readonly DateTimeOffset DecemberFirst = new(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(1));

    private readonly FakeSpendSheet _sheet = new();

    private Task<AddSpendResult> Add(string? amount, DateTimeOffset? now = null)
        => Add(SpendCategory.Daily, amount, null, now);

    private Task<AddSpendResult> Add(SpendCategory category, string? amount, string? description, DateTimeOffset? now = null)
        => new AddSpendService(_sheet, new FixedClock(now ?? DecemberFirst))
            .AddAsync(category, amount, description, CancellationToken.None);

    private static void Fill(FakeTab tab, int column, int firstRow, int lastRow)
    {
        for (var row = firstRow; row <= lastRow; row++)
        {
            tab[column, row] = "10";
        }
    }

    [Fact]
    public async Task Appends_below_last_value()
    {
        Fill(_sheet.AddSheet(December), B, 4, 41);
        var oldTotal = _sheet.Total(December);

        var result = await Add("12,5");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal(42, result.Row);
        Assert.Equal(12.5m, result.Amount);
        Assert.Equal(oldTotal + 12.5m, result.CategoryTotal);
        Assert.Same(SpendCategory.Daily, result.Category);
        Assert.Equal([(December, B, 42, 12.5m, (string?)null)], _sheet.Writes);
    }

    [Theory]
    [MemberData(nameof(AllCategories))]
    public async Task Reads_the_sheet_once_before_writing(SpendCategory category)
    {
        Fill(_sheet.AddSheet(December), category.AmountColumn, 4, 10);

        var result = await Add(category, "3", "note");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal(11, result.Row);
        Assert.Equal(1, _sheet.ReadCount);
        Assert.Equal(1, _sheet.WriteAttempts);
    }

    public static TheoryData<SpendCategory> AllCategories() => new(SpendCategory.All);

    [Fact]
    public async Task Empty_column_writes_row_4()
    {
        _sheet.AddSheet(December);

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal(4, result.Row);
    }

    [Fact]
    public async Task Formula_cell_counts_as_filled()
    {
        var tab = _sheet.AddSheet(December);
        tab[B, 4] = "5";
        tab[B, 5] = "=124+40";

        var result = await Add("7");

        Assert.Equal(6, result.Row);
    }

    [Fact]
    public async Task Text_cell_counts_as_filled()
    {
        var tab = _sheet.AddSheet(December);
        tab[B, 4] = "5";
        tab[B, 5] = "zwrot";

        var result = await Add("7");

        Assert.Equal(6, result.Row);
    }

    [Fact]
    public async Task Gap_is_not_filled()
    {
        var tab = _sheet.AddSheet(December);
        tab[B, 4] = "5";
        tab[B, 5] = "";
        tab[B, 6] = "7";

        var result = await Add("7");

        Assert.Equal(7, result.Row);
    }

    [Fact]
    public async Task Column_full()
    {
        Fill(_sheet.AddSheet(December), B, 4, 97);

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.ColumnFull, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Last_row_from_formula()
    {
        Fill(_sheet.AddSheet(December, "=SUM(B4:B10)"), B, 4, 10);

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.ColumnFull, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Unexpected_total_formula()
    {
        _sheet.AddSheet(December, "2971.63");

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.TotalFormulaUnexpected, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Total_of_another_column_is_unexpected()
    {
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.Fuel, 1] = "=SUM(B4:B97)";

        var result = await Add(SpendCategory.Fuel, "7", null);

        Assert.Equal(AddSpendStatus.TotalFormulaUnexpected, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Sheet_missing()
    {
        _sheet.AddSheet("XI 2026");

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.SheetMissing, result.Status);
        Assert.Equal(December, result.SheetName);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Invalid_amount()
    {
        _sheet.AddSheet(December);

        var result = await Add("abc");

        Assert.Equal(AddSpendStatus.InvalidAmount, result.Status);
        Assert.Equal(0, _sheet.ReadCount);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task No_access()
    {
        _sheet.AddSheet(December);
        _sheet.DenyAccess = true;

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.NoAccess, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Read_fails()
    {
        _sheet.AddSheet(December);
        _sheet.FailReads = true;

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.Failed, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Write_fails_cell_empty()
    {
        _sheet.AddSheet(December);
        _sheet.FailWriteBeforeStoring = true;

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.Failed, result.Status);
        Assert.Empty(_sheet.Writes);
    }

    [Fact]
    public async Task Write_unclear_but_stored()
    {
        Fill(_sheet.AddSheet(December), B, 4, 5);
        _sheet.FailWriteAfterStoring = true;

        var result = await Add("7,25");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal(6, result.Row);
        Assert.Equal(27.25m, result.CategoryTotal);
        Assert.Equal(1, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Write_unclear_other_value()
    {
        _sheet.AddSheet(December);
        _sheet.StoreDifferentValueThenFail = true;

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task Write_unclear_reread_fails()
    {
        _sheet.AddSheet(December);
        _sheet.FailWriteBeforeStoring = true;
        _sheet.FailRereadAfterWrite = true;

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task Total_read_fails_after_save()
    {
        _sheet.AddSheet(December);
        _sheet.FailTotalRead = true;

        var result = await Add("7");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Null(result.CategoryTotal);
        Assert.Single(_sheet.Writes);
    }

    [Fact]
    public async Task Uses_local_date_for_sheet()
    {
        _sheet.AddSheet(December);
        _sheet.AddSheet("I 2027");

        var result = await Add("7", new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.FromHours(1)));

        Assert.Equal("I 2027", result.SheetName);
        Assert.Equal([("I 2027", B, 4, 7m, (string?)null)], _sheet.Writes);
    }

    [Fact]
    public async Task Uses_local_date_not_utc_date_at_month_start()
    {
        _sheet.AddSheet(December);
        _sheet.AddSheet("I 2027");

        // 00:30 local on 1 January is still 31 December in UTC.
        var result = await Add("7", new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.FromHours(1)));

        Assert.Equal("I 2027", result.SheetName);
    }

    // Categories other than column B.

    [Fact]
    public async Task Fuel_goes_to_column_E()
    {
        var tab = _sheet.AddSheet(December);
        Fill(tab, SheetLayout.Fuel, 4, 6);
        Fill(tab, B, 4, 20);

        var result = await Add(SpendCategory.Fuel, "250", null);

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal([(December, SheetLayout.Fuel, 7, 250m, (string?)null)], _sheet.Writes);
        Assert.Equal(280m, result.CategoryTotal);
    }

    [Fact]
    public async Task Description_is_written_next_to_the_amount()
    {
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.OtherText, 4] = "prezent";
        tab[SheetLayout.Other, 4] = "120";

        var result = await Add(SpendCategory.Other, "45,99", "  buty dla Zosi ");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal([(December, SheetLayout.Other, 5, 45.99m, (string?)"buty dla Zosi")], _sheet.Writes);
        Assert.Equal("buty dla Zosi", tab[SheetLayout.OtherText, 5]);
    }

    [Fact]
    public async Task Description_is_optional()
    {
        _sheet.AddSheet(December);

        var result = await Add(SpendCategory.Chess, "80", "   ");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal([(December, SheetLayout.Chess, 4, 80m, (string?)null)], _sheet.Writes);
    }

    [Fact]
    public async Task Description_is_ignored_for_a_category_without_one()
    {
        _sheet.AddSheet(December);

        await Add(SpendCategory.Daily, "5", "chleb");

        Assert.Equal([(December, B, 4, 5m, (string?)null)], _sheet.Writes);
    }

    [Fact]
    public async Task Description_is_put_on_one_line_and_cut()
    {
        _sheet.AddSheet(December);
        var longText = "a\nb " + new string('x', 200);

        await Add(SpendCategory.Other, "5", longText);

        var written = _sheet.Writes.Single().Description!;
        Assert.StartsWith("a b x", written);
        Assert.Equal(AddSpendService.MaxDescriptionLength, written.Length);
    }

    [Fact]
    public async Task Row_with_only_a_description_counts_as_filled()
    {
        // A manual regular payment in a new month: the description stays, the amount is not paid yet.
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.School, 4] = "300";
        tab[SheetLayout.SchoolText, 5] = "obiady";

        var result = await Add(SpendCategory.School, "15", "wycieczka");

        Assert.Equal(6, result.Row);
        Assert.Equal("", tab[SheetLayout.School, 5]);
    }

    [Fact]
    public async Task Paired_column_full_when_last_description_is_filled()
    {
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.ChessText, 97] = "turniej";

        var result = await Add(SpendCategory.Chess, "15", null);

        Assert.Equal(AddSpendStatus.ColumnFull, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Header_not_matching_writes_nothing()
    {
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.ChessText, SpendCategory.HeaderRow] = "Basen";

        var result = await Add(SpendCategory.Chess, "15", "turniej");

        Assert.Equal(AddSpendStatus.HeaderUnexpected, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Header_with_spaces_around_matches()
    {
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.Fuel, SpendCategory.HeaderRow] = " Paliwo ";

        var result = await Add(SpendCategory.Fuel, "15", null);

        Assert.Equal(AddSpendStatus.Saved, result.Status);
    }

    [Fact]
    public async Task Unclear_write_in_paired_column_checks_the_amount_cell()
    {
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.School, 4] = "300";
        _sheet.FailWriteAfterStoring = true;

        var result = await Add(SpendCategory.School, "15", "zeszyty");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal(5, result.Row);
    }

    // Never a regular payment.

    [Fact]
    public async Task Empty_regular_payment_slot_is_not_used()
    {
        // H5 is a manual regular payment with no description and no amount yet: it still belongs to that payment.
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.SchoolText, 4] = "obiady";
        tab[SheetLayout.School, 4] = "300";
        tab.Backgrounds[(SheetLayout.School, 4)] = SheetLayout.AutomaticPaymentColor;
        tab.Backgrounds[(SheetLayout.School, 5)] = SheetLayout.ManualPaymentColor;

        var result = await Add(SpendCategory.School, "15", "zeszyty");

        Assert.Equal(AddSpendStatus.Saved, result.Status);
        Assert.Equal(6, result.Row);
    }

    [Fact]
    public async Task New_payment_goes_below_the_lowest_regular_payment()
    {
        var tab = _sheet.AddSheet(December);
        tab[SheetLayout.Other, 4] = "50";
        tab.Backgrounds[(SheetLayout.Other, 9)] = SheetLayout.AutomaticPaymentColor;

        var result = await Add(SpendCategory.Other, "15", null);

        Assert.Equal(10, result.Row);
    }

    [Fact]
    public async Task Other_colors_do_not_hold_a_row()
    {
        var tab = _sheet.AddSheet(December);
        tab.Backgrounds[(B, 4)] = "#d9ead3";
        tab.Backgrounds[(B, 5)] = SheetLayout.NoColor;

        var result = await Add("7");

        Assert.Equal(4, result.Row);
    }

    [Fact]
    public async Task Regular_payment_color_in_the_last_counted_row_means_full()
    {
        var tab = _sheet.AddSheet(December);
        tab.Backgrounds[(SheetLayout.School, 97)] = SheetLayout.ManualPaymentColor;

        var result = await Add(SpendCategory.School, "15", null);

        Assert.Equal(AddSpendStatus.ColumnFull, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }

    [Fact]
    public async Task Background_read_fails_writes_nothing()
    {
        _sheet.AddSheet(December);
        _sheet.FailReads = true;

        var result = await Add(SpendCategory.School, "15", null);

        Assert.Equal(AddSpendStatus.Failed, result.Status);
        Assert.Equal(0, _sheet.WriteAttempts);
    }
}
