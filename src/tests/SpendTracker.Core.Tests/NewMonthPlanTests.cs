using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class NewMonthPlanTests
{
    private const string Auto = SheetLayout.AutomaticPaymentColor;
    private const string Manual = SheetLayout.ManualPaymentColor;
    private const string None = SheetLayout.NoColor;

    private static IReadOnlyList<CellBlock> Plan(params string[] backgrounds)
    {
        Assert.True(NewMonthPlan.TryForPayments(6, 7, 4, backgrounds, out var blocks, out _));
        return blocks;
    }

    [Fact]
    public void AutomaticPayment_IsLeftAlone()
        => Assert.Empty(Plan(Auto, Auto));

    [Fact]
    public void ManualPayment_LosesItsAmountOnly()
        => Assert.Equal([new CellBlock(7, 7, 4, 4)], Plan(Manual));

    [Fact]
    public void RowWithNoColor_LosesAmountAndDescription()
        => Assert.Equal([new CellBlock(6, 7, 4, 4)], Plan(None));

    [Fact]
    public void RowsNextToEachOther_AreJoined()
        => Assert.Equal(
            [new CellBlock(7, 7, 4, 5), new CellBlock(6, 7, 7, 9), new CellBlock(7, 7, 10, 10)],
            Plan(Manual, Manual, Auto, None, None, None, Manual));

    [Fact]
    public void ColorInUpperCase_IsKnown()
        => Assert.Empty(Plan("#FFF2CC"));

    [Fact]
    public void UnknownColor_GivesNoBlocks_AndTheRow()
    {
        var known = NewMonthPlan.TryForPayments(6, 7, 4, [None, Manual, "#00ff00", None], out var blocks, out var row);

        Assert.False(known);
        Assert.Empty(blocks);
        Assert.Equal(6, row);
    }
}
