namespace SpendTracker.Core;

/// <summary>The small part of the spreadsheet that the "add a spend" flow needs.</summary>
public interface ISpendSheet
{
    /// <summary>
    /// The cells of one column from <paramref name="firstRow"/> to <paramref name="lastRow"/> as entered:
    /// formulas as text, numbers in invariant format, empty cells as "".
    /// Always returns lastRow - firstRow + 1 items.
    /// </summary>
    Task<IReadOnlyList<string>> ReadCellsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct);

    /// <summary>
    /// The background color of each cell of one column, from <paramref name="firstRow"/> to <paramref name="lastRow"/>,
    /// written like "#fff2cc" in lower case. A cell with no color gives "#ffffff".
    /// Always returns lastRow - firstRow + 1 items.
    /// </summary>
    Task<IReadOnlyList<string>> ReadBackgroundsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct);

    /// <summary>
    /// Writes a number into <paramref name="amountColumn"/> and, when <paramref name="description"/> is given,
    /// the text into <paramref name="descriptionColumn"/> of the same row, in one request that also gives the
    /// written cells the look of a single payment: no background and no italic. The amount cell also gets
    /// the number format of the cell above it (when the row is below the first amount row).
    /// The description column must be the column directly left of the amount column.
    /// </summary>
    Task WriteSpendAsync(
        string sheetName, int row, int amountColumn, decimal amount, int? descriptionColumn, string? description, CancellationToken ct);

    /// <summary>The calculated value of the total in row 1 of the column.</summary>
    Task<decimal> ReadTotalAsync(string sheetName, int column, CancellationToken ct);
}

/// <summary>The month sheet does not exist. Nothing was sent to it.</summary>
public sealed class SheetNotFoundException(string sheetName)
    : Exception($"Sheet \"{sheetName}\" does not exist.")
{
    public string SheetName { get; } = sheetName;
}

/// <summary>The key is not accepted or the document is not shared with the robot account.</summary>
public sealed class SheetAccessDeniedException(Exception inner)
    : Exception("Access to the spreadsheet was refused.", inner);

/// <summary>No network, a timeout, or any other failure where the outcome may be unknown.</summary>
public sealed class SheetUnavailableException(Exception inner)
    : Exception("The spreadsheet could not be reached.", inner);
