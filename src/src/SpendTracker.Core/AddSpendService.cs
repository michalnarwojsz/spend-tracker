using System.Globalization;

namespace SpendTracker.Core;

/// <summary>
/// Adds one single payment, with an optional description, at the bottom of a category's column in the
/// current month's sheet. It never adds a regular payment: it never writes into a row that holds one,
/// and the written cells always get a normal background. Writes nothing when anything about the sheet
/// is not as expected.
/// </summary>
public sealed class AddSpendService(ISpendSheet sheet, TimeProvider clock)
{
    /// <summary>The longest description kept. Longer text is cut.</summary>
    public const int MaxDescriptionLength = 100;

    /// <param name="description">Kept only for a category with a description column. Empty means none.</param>
    public async Task<AddSpendResult> AddAsync(SpendCategory category, string? amountText, string? description, CancellationToken ct)
    {
        // Taken once, so one call can never be split between two months.
        var sheetName = MonthSheetName.For(DateOnly.FromDateTime(clock.GetLocalNow().DateTime));

        if (!AmountParser.TryParse(amountText, out var amount))
        {
            return new AddSpendResult(AddSpendStatus.InvalidAmount, sheetName, category);
        }

        return await AddToSheetAsync(sheetName, category, amount, description, marker: null, ct);
    }

    /// <summary>
    /// Adds an amount that was already read to the given month sheet. Used for entries kept on the phone,
    /// which go to the sheet of the month they were typed in, whenever they are sent.
    /// </summary>
    /// <param name="marker">
    /// An id written together with the amount, in the same request. With a marker, a write whose outcome is
    /// not known is not checked here but gives <see cref="AddSpendStatus.Unknown"/> at once: the caller asks
    /// <see cref="ISpendSheet.HasMarkerAsync"/> later, when any late request has surely arrived, and gets a sure answer.
    /// </param>
    public async Task<AddSpendResult> AddToSheetAsync(
        string sheetName, SpendCategory category, decimal amount, string? description, string? marker, CancellationToken ct)
    {
        if (amount <= 0m)
        {
            return new AddSpendResult(AddSpendStatus.InvalidAmount, sheetName, category);
        }

        var note = category.HasDescription ? CleanDescription(description) : null;

        int row;
        try
        {
            // One read holds everything the checks need: the header, the total formula and the used rows.
            var firstColumn = Math.Min(category.DescriptionColumn ?? category.AmountColumn, category.HeaderColumn);
            var lastColumn = Math.Max(category.AmountColumn, category.HeaderColumn);
            var rows = await sheet.ReadColumnsAsync(sheetName, firstColumn, lastColumn, ct);
            SheetCell Cell(int column, int cellRow) => CellAt(rows, firstColumn, column, cellRow);

            // The header proves the column still holds this category, so an amount never lands in the wrong column.
            if (!string.Equals(Cell(category.HeaderColumn, SpendCategory.HeaderRow).Entered.Trim(), category.Header, StringComparison.Ordinal))
            {
                return new AddSpendResult(AddSpendStatus.HeaderUnexpected, sheetName, category);
            }

            if (!TotalRange.TryGetLastRow(Cell(category.AmountColumn, SheetLayout.TotalsRow).Entered, category.AmountLetter, out var lastRow))
            {
                return new AddSpendResult(AddSpendStatus.TotalFormulaUnexpected, sheetName, category);
            }

            var cells = Enumerable.Range(TotalRange.FirstRow, lastRow - TotalRange.FirstRow + 1)
                .Select(cellRow => (
                    Amount: Cell(category.AmountColumn, cellRow),
                    Description: category.DescriptionColumn is { } descriptionColumn ? Cell(descriptionColumn, cellRow).Entered : ""))
                .ToList();

            row = NextFreeRow(cells);
            if (row > lastRow)
            {
                return new AddSpendResult(AddSpendStatus.ColumnFull, sheetName, category);
            }
        }
        catch (SheetNotFoundException)
        {
            return new AddSpendResult(AddSpendStatus.SheetMissing, sheetName, category);
        }
        catch (SheetAccessDeniedException)
        {
            return new AddSpendResult(AddSpendStatus.NoAccess, sheetName, category);
        }
        catch (SheetUnavailableException)
        {
            return new AddSpendResult(AddSpendStatus.Failed, sheetName, category);
        }

        try
        {
            await sheet.WriteSpendAsync(sheetName, row, category.AmountColumn, amount, category.DescriptionColumn, note, marker, ct);
        }
        catch (SheetNotFoundException)
        {
            return new AddSpendResult(AddSpendStatus.SheetMissing, sheetName, category);
        }
        catch (SheetAccessDeniedException)
        {
            return new AddSpendResult(AddSpendStatus.NoAccess, sheetName, category);
        }
        catch (SheetUnavailableException) when (marker is not null)
        {
            return new AddSpendResult(AddSpendStatus.Unknown, sheetName, category, Row: row);
        }
        catch (SheetUnavailableException)
        {
            // The outcome of the write is not known. Look at the cell to find out.
            var status = await CheckUnclearWriteAsync(sheetName, category.AmountColumn, row, amount, ct);
            if (status != AddSpendStatus.Saved)
            {
                return new AddSpendResult(status, sheetName, category);
            }
        }

        if (marker is not null)
        {
            // Sent in the background: nobody sees the total, so it is not read.
            return new AddSpendResult(AddSpendStatus.Saved, sheetName, category, amount, null, row);
        }

        decimal? total;
        try
        {
            total = await sheet.ReadTotalAsync(sheetName, category.AmountColumn, ct);
        }
        catch (Exception e) when (e is SheetNotFoundException or SheetAccessDeniedException or SheetUnavailableException)
        {
            // The amount is saved. Only the new total could not be read.
            total = null;
        }

        return new AddSpendResult(AddSpendStatus.Saved, sheetName, category, amount, total, row);
    }

    /// <summary>Trimmed and on one line; null when nothing is left.</summary>
    public static string? CleanDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var oneLine = string.Join(' ', description.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (oneLine.Length > MaxDescriptionLength)
        {
            oneLine = oneLine[..MaxDescriptionLength].TrimEnd();
        }

        return oneLine.Length == 0 ? null : oneLine;
    }

    /// <summary>
    /// The row below the last used row, so a new payment always goes to the bottom of the column. A row is
    /// used when its amount cell holds anything (a formula or text too), when its description is filled
    /// (a payment with no amount yet), or when its amount cell has a regular payment's color, even empty.
    /// </summary>
    private static int NextFreeRow(IReadOnlyList<(SheetCell Amount, string Description)> cells)
    {
        for (var index = cells.Count - 1; index >= 0; index--)
        {
            var (amount, description) = cells[index];
            if (!string.IsNullOrWhiteSpace(amount.Entered)
                || !string.IsNullOrWhiteSpace(description)
                || SheetLayout.IsRegularPaymentColor(amount.Background))
            {
                return TotalRange.FirstRow + index + 1;
            }
        }

        return TotalRange.FirstRow;
    }

    /// <summary>One cell of a read that started at <paramref name="firstColumn"/>; a cell left out of the read is empty.</summary>
    private static SheetCell CellAt(IReadOnlyList<IReadOnlyList<SheetCell>> rows, int firstColumn, int column, int row)
    {
        var index = column - firstColumn;
        return row - 1 < rows.Count && index >= 0 && index < rows[row - 1].Count ? rows[row - 1][index] : SheetCell.Empty;
    }

    private async Task<AddSpendStatus> CheckUnclearWriteAsync(string sheetName, int column, int row, decimal amount, CancellationToken ct)
    {
        string cell;
        try
        {
            cell = CellAt(await sheet.ReadColumnsAsync(sheetName, column, column, ct), column, column, row).Entered;
        }
        catch (Exception e) when (e is SheetNotFoundException or SheetAccessDeniedException or SheetUnavailableException)
        {
            return AddSpendStatus.Unknown;
        }

        if (string.IsNullOrWhiteSpace(cell))
        {
            return AddSpendStatus.Failed;
        }

        var holdsAmount = decimal.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var stored)
                          && stored == amount;
        return holdsAmount ? AddSpendStatus.Saved : AddSpendStatus.Unknown;
    }
}
