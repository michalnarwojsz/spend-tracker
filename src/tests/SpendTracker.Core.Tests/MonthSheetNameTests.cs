using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class MonthSheetNameTests
{
    [Theory]
    [InlineData(2026, 12, 1, "XII 2026")]
    [InlineData(2027, 1, 15, "I 2027")]
    [InlineData(2026, 4, 30, "IV 2026")]
    [InlineData(2026, 9, 9, "IX 2026")]
    public void MonthSheetName_For(int y, int m, int d, string expected)
        => Assert.Equal(expected, MonthSheetName.For(new DateOnly(y, m, d)));

    [Theory]
    [InlineData("XII 2026", 2026, 12)]
    [InlineData("I 2027", 2027, 1)]
    [InlineData("IV 2024", 2024, 4)]
    [InlineData("IX 2025", 2025, 9)]
    public void MonthSheetName_TryParse_Accepts(string name, int year, int month)
    {
        Assert.True(MonthSheetName.TryParse(name, out var parsed));
        Assert.Equal(new DateOnly(year, month, 1), parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("długi")]
    [InlineData("XIII 2026")]
    [InlineData("xii 2026")]
    [InlineData("XII 26")]
    [InlineData("XII  2026")]
    [InlineData(" XII 2026")]
    [InlineData("XII 2026 kopia")]
    [InlineData("12 2026")]
    [InlineData("XII 0000")]
    public void MonthSheetName_TryParse_Refuses(string? name)
        => Assert.False(MonthSheetName.TryParse(name, out _));
}
