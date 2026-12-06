namespace SpendTracker.Core;

/// <summary>One sheet of the spreadsheet: its name, Google's own id for it, and its place in the row of sheets.</summary>
public sealed record SheetTab(string Title, int Id, int Index);

/// <summary>
/// A block of cells. Columns are counted from zero, rows from one, and both ends are part of the block.
/// </summary>
public sealed record CellBlock(int FirstColumn, int LastColumn, int FirstRow, int LastRow);

/// <summary>The part of the spreadsheet that the "new month sheet" flow needs.</summary>
public interface IMonthSheets
{
    /// <summary>All sheets of the spreadsheet, in the order they are shown.</summary>
    Task<IReadOnlyList<SheetTab>> ListTabsAsync(CancellationToken ct);

    /// <summary>
    /// Row 1 of the sheet from column A to column T as entered: formulas as text, empty cells as "".
    /// Always returns <see cref="SheetLayout.ColumnCount"/> items.
    /// </summary>
    Task<IReadOnlyList<string>> ReadTotalsRowAsync(string sheetName, CancellationToken ct);

    /// <summary>
    /// The background color of each cell of one column, from <paramref name="firstRow"/> to
    /// <paramref name="lastRow"/>, written like "#fff2cc" in lower case. A cell with no color gives "#ffffff".
    /// Always returns lastRow - firstRow + 1 items.
    /// </summary>
    Task<IReadOnlyList<string>> ReadBackgroundsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct);

    /// <summary>
    /// Makes a copy of <paramref name="source"/> named <paramref name="newTitle"/>, puts it in front of the
    /// source, and empties the given blocks in the copy. Only values are removed; the look of the cells stays.
    /// Either all of it happens or none of it.
    /// </summary>
    Task CreateCopyAsync(SheetTab source, string newTitle, IReadOnlyList<CellBlock> blocksToClear, CancellationToken ct);
}
