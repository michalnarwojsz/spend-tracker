using System.Globalization;

namespace SpendTracker.Core;

/// <summary>The text shown to the user for each result.</summary>
public static class SpendMessages
{
    // Polish style: comma as the decimal mark, non-breaking space as the thousands mark.
    // Written out here so the text does not depend on the culture data of the device.
    private static readonly NumberFormatInfo PolishNumbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberGroupSizes = [3],
    };

    /// <summary>Shown when a new amount is confirmed while an earlier one is still on its way.</summary>
    public const string StillSending = "The previous amount is still being sent. Wait a moment and try again.";

    public static string For(AddSpendResult result)
    {
        var s = result.SheetName;
        var category = result.Category;
        var c = category.AmountLetter;
        return result.Status switch
        {
            AddSpendStatus.Saved when result.CategoryTotal is { } total
                => $"Added {Money(result.Amount)} to {category.Header}. Total: {Money(total)}",
            AddSpendStatus.Saved => $"Added {Money(result.Amount)} to {category.Header}.",
            AddSpendStatus.InvalidAmount => "Enter an amount greater than zero, with at most two decimal places.",
            AddSpendStatus.SheetMissing => $"Sheet \"{s}\" does not exist. Nothing was saved.",
            AddSpendStatus.HeaderUnexpected
                => $"Cell {category.HeaderCell} in \"{s}\" is not \"{category.Header}\". Nothing was saved.",
            AddSpendStatus.TotalFormulaUnexpected => $"Cell {c}1 in \"{s}\" is not a SUM of column {c} from row 4. Nothing was saved.",
            AddSpendStatus.ColumnFull => $"Column {c} in \"{s}\" is full. Nothing was saved.",
            AddSpendStatus.NoAccess => "The app has no access to the spreadsheet. Nothing was saved.",
            AddSpendStatus.Failed => "Could not reach the spreadsheet. Nothing was saved. Try again.",
            _ => "Not sure if the amount was saved. Check the spreadsheet before trying again.",
        };
    }

    private static string Money(decimal? amount) => (amount ?? 0m).ToString("N2", PolishNumbers) + " zł";
}
