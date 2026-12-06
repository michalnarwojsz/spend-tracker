using System.Globalization;
using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public class AmountParserTests
{
    [Theory]
    [InlineData("12,5", "12.5")]
    [InlineData("12.50", "12.50")]
    [InlineData("7", "7")]
    [InlineData(" 7 ", "7")]
    [InlineData("0,01", "0.01")]
    public void AmountParser_Accepts(string text, string expected)
    {
        Assert.True(AmountParser.TryParse(text, out var amount));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), amount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0,00")]
    [InlineData("-3")]
    [InlineData("1.234")]
    [InlineData("abc")]
    [InlineData("1 234,50")]
    [InlineData("1.234,50")]
    [InlineData("12,5,0")]
    [InlineData(",5")]
    [InlineData("5,")]
    [InlineData("12345678")]
    public void AmountParser_Refuses(string? text)
        => Assert.False(AmountParser.TryParse(text, out _));
}

public class AmountParserZeroTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("0,00")]
    public void Zero_IsRefusedByDefault_AndAcceptedWhenAllowed(string text)
    {
        Assert.False(AmountParser.TryParse(text, out _));
        Assert.True(AmountParser.TryParse(text, allowZero: true, out var amount));
        Assert.Equal(0m, amount);
    }
}
