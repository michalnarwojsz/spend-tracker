namespace SpendTracker.Core;

/// <summary>The small part of the spreadsheet that the "add a spend" flow needs.</summary>
public interface ISpendSheet
{
    /// <summary>
    /// The cells of the given columns from row 1 down, in one read: what was entered, what is shown and the
    /// background. Item 0 is row 1. Every row has lastColumn - firstColumn + 1 cells. Empty rows at the end
    /// may be left out.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<SheetCell>>> ReadColumnsAsync(string sheetName, int firstColumn, int lastColumn, CancellationToken ct);

    /// <summary>
    /// Writes a number into <paramref name="amountColumn"/> and, when <paramref name="description"/> is given,
    /// the text into <paramref name="descriptionColumn"/> of the same row, in one request that also gives the
    /// written cells the look of a single payment: no background and no italic. The amount cell also gets
    /// the number format of the cell above it (when the row is below the first amount row).
    /// The description column must be the column directly left of the amount column.
    /// When <paramref name="marker"/> is given, the same request leaves that invisible mark in the spreadsheet,
    /// so <see cref="HasMarkerAsync"/> can later tell for certain whether this write happened.
    /// </summary>
    Task WriteSpendAsync(
        string sheetName, int row, int amountColumn, decimal amount, int? descriptionColumn, string? description, string? marker,
        CancellationToken ct);

    /// <summary>True when a write with this marker is in the spreadsheet. Throws when the spreadsheet cannot answer.</summary>
    Task<bool> HasMarkerAsync(string marker, CancellationToken ct);

    /// <summary>Removes every marker the app left. Call it only when no write with a marker is still in doubt.</summary>
    Task RemoveMarkersAsync(CancellationToken ct);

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
