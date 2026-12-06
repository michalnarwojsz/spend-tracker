namespace SpendTracker.Core;

/// <summary>
/// Where things are in a month sheet. See docs/sheet-format.md.
/// Columns are counted from zero, so column A is 0 and column B is 1.
/// </summary>
public static class SheetLayout
{
    /// <summary>The row with the column totals.</summary>
    public const int TotalsRow = 1;

    /// <summary>The number of columns read from the totals row: A to T.</summary>
    public const int ColumnCount = 20;

    public const int Daily = 1; // B
    public const int Fuel = 4; // E
    public const int SchoolText = 6; // G
    public const int School = 7; // H
    public const int RegularText = 8; // I
    public const int Regular = 9; // J
    public const int ChessText = 10; // K
    public const int Chess = 11; // L
    public const int OtherText = 12; // M
    public const int Other = 13; // N
    public const int IncomeText = 18; // S
    public const int Income = 19; // T

    /// <summary>Background of a regular payment that the bank sends by itself.</summary>
    public const string AutomaticPaymentColor = "#fff2cc";

    /// <summary>Background of a regular payment that must be sent by hand every month.</summary>
    public const string ManualPaymentColor = "#fce5cd";

    /// <summary>A cell with this background counts as a cell with no color.</summary>
    public const string NoColor = "#ffffff";

    /// <summary>True for the background of a regular payment, automatic or manual.</summary>
    public static bool IsRegularPaymentColor(string background)
        => string.Equals(background, AutomaticPaymentColor, StringComparison.OrdinalIgnoreCase)
           || string.Equals(background, ManualPaymentColor, StringComparison.OrdinalIgnoreCase);

    /// <summary>The letter of a column from A to Z.</summary>
    public static string Letter(int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, 25);
        return ((char)('A' + column)).ToString();
    }
}
