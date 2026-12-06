using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class SpendMessagesTests
{
    private const string Sheet = "XII 2026";

    // pl-PL style uses a non-breaking space as the thousands mark.
    private static string Message(AddSpendResult result) => SpendMessages.For(result).Replace(' ', ' ');

    [Fact]
    public void Saved_with_total()
        => Assert.Equal(
            "Added 12,50 zł to Na życie (jedzenie+chemia). Total: 2 983,91 zł",
            Message(new AddSpendResult(AddSpendStatus.Saved, Sheet, SpendCategory.Daily, 12.5m, 2983.91m, 42)));

    [Fact]
    public void Saved_without_total()
        => Assert.Equal(
            "Added 12,50 zł to Szachy.",
            Message(new AddSpendResult(AddSpendStatus.Saved, Sheet, SpendCategory.Chess, 12.5m, null, 42)));

    [Theory]
    [InlineData(AddSpendStatus.InvalidAmount, "Enter an amount greater than zero, with at most two decimal places.")]
    [InlineData(AddSpendStatus.SheetMissing, "Sheet \"XII 2026\" does not exist. Nothing was saved.")]
    [InlineData(AddSpendStatus.TotalFormulaUnexpected, "Cell B1 in \"XII 2026\" is not a SUM of column B from row 4. Nothing was saved.")]
    [InlineData(AddSpendStatus.ColumnFull, "Column B in \"XII 2026\" is full. Nothing was saved.")]
    [InlineData(AddSpendStatus.NoAccess, "The app has no access to the spreadsheet. Nothing was saved.")]
    [InlineData(AddSpendStatus.Failed, "Could not reach the spreadsheet. Nothing was saved. Try again.")]
    [InlineData(AddSpendStatus.Unknown, "Not sure if the amount was saved. Check the spreadsheet before trying again.")]
    public void Not_saved(AddSpendStatus status, string expected)
        => Assert.Equal(expected, Message(new AddSpendResult(status, Sheet, SpendCategory.Daily)));

    [Fact]
    public void Messages_name_the_category_column()
    {
        Assert.Equal(
            "Column L in \"XII 2026\" is full. Nothing was saved.",
            Message(new AddSpendResult(AddSpendStatus.ColumnFull, Sheet, SpendCategory.Chess)));
        Assert.Equal(
            "Cell N1 in \"XII 2026\" is not a SUM of column N from row 4. Nothing was saved.",
            Message(new AddSpendResult(AddSpendStatus.TotalFormulaUnexpected, Sheet, SpendCategory.Other)));
    }

    [Fact]
    public void Header_unexpected()
        => Assert.Equal(
            "Cell K3 in \"XII 2026\" is not \"Szachy\". Nothing was saved.",
            Message(new AddSpendResult(AddSpendStatus.HeaderUnexpected, Sheet, SpendCategory.Chess)));
}
