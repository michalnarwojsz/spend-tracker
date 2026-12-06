namespace SpendTracker.Core;

/// <summary>One cell of a sheet, as the regular payments flow needs it.</summary>
/// <param name="Entered">What was typed into the cell: a formula as text, a number in invariant format, or "" when empty.</param>
/// <param name="Shown">What the spreadsheet shows in the cell, for example "100,00 zł".</param>
/// <param name="Background">The background color written like "#fff2cc" in lower case. No color gives "#ffffff".</param>
public sealed record SheetCell(string Entered, string Shown, string Background)
{
    public static SheetCell Empty { get; } = new("", "", SheetLayout.NoColor);
}

/// <summary>The part of the spreadsheet that the regular payments flow needs.</summary>
public interface IRegularPaymentsSheet
{
    /// <summary>
    /// The cells of the given columns from row 1 down. Item 0 is row 1. Every row has
    /// lastColumn - firstColumn + 1 cells. Empty rows at the end may be left out.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<SheetCell>>> ReadColumnsAsync(string sheetName, int firstColumn, int lastColumn, CancellationToken ct);

    /// <summary>Writes a number into one cell. The look of the cell is not changed.</summary>
    Task WriteAmountAsync(string sheetName, int column, int row, decimal amount, CancellationToken ct);
}
