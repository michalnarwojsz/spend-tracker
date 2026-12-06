using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class TotalRangeTests
{
    [Theory]
    [InlineData("=SUM(B4:B97)", 97)]
    [InlineData("=sum(b4:b97)", 97)]
    [InlineData("=SUM($B$4:$B$120)", 120)]
    [InlineData("=SUMA(B4:B97)", 97)]
    [InlineData(" = SUM( B4 : B97 ) ", 97)]
    public void TotalRange_Accepts(string formula, int expected)
    {
        Assert.True(TotalRange.TryGetLastRow(formula, out var lastRow));
        Assert.Equal(expected, lastRow);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2971.63")]
    [InlineData("=SUM(C4:C97)")]
    [InlineData("=SUM(B5:B97)")]
    [InlineData("=SUM(B4:B3)")]
    [InlineData("=SUM(B4:B97)+1")]
    [InlineData("=SUM(B4:C97)")]
    public void TotalRange_Refuses(string? formula)
        => Assert.False(TotalRange.TryGetLastRow(formula, out _));

    [Theory]
    [InlineData("=SUM(H4:H97)", "H", 97)]
    [InlineData("=SUM(T4:T17)", "T", 17)]
    [InlineData("=sum(n4:n99)", "N", 99)]
    public void TotalRange_OtherColumn_Accepts(string formula, string column, int expected)
    {
        Assert.True(TotalRange.TryGetLastRow(formula, column, out var lastRow));
        Assert.Equal(expected, lastRow);
    }

    [Theory]
    [InlineData("=SUM(B4:B97)", "H")]
    [InlineData("=SUM(H4:J97)", "H")]
    [InlineData("=SUM(B1:P1)", "Q")]
    [InlineData("", "T")]
    public void TotalRange_OtherColumn_Refuses(string formula, string column)
        => Assert.False(TotalRange.TryGetLastRow(formula, column, out _));

    [Theory]
    [InlineData("abc", null, "https://docs.google.com/spreadsheets/d/abc/edit")]
    [InlineData("abc", 0, "https://docs.google.com/spreadsheets/d/abc/edit#gid=0")]
    [InlineData("a-b_c", 1234567, "https://docs.google.com/spreadsheets/d/a-b_c/edit#gid=1234567")]
    public void SheetLink_For(string spreadsheetId, int? sheetId, string expected)
        => Assert.Equal(expected, SheetLink.For(spreadsheetId, sheetId));
}
