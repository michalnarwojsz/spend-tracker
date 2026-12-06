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

        var note = category.HasDescription ? CleanDescription(description) : null;

        int row;
        try
        {
            // The header proves the column still holds this category, so an amount never lands in the wrong column.
            var header = await sheet.ReadCellsAsync(sheetName, category.HeaderColumn, SpendCategory.HeaderRow, SpendCategory.HeaderRow, ct);
            if (!string.Equals(First(header).Trim(), category.Header, StringComparison.Ordinal))
            {
                return new AddSpendResult(AddSpendStatus.HeaderUnexpected, sheetName, category);
            }

            var totalFormula = await sheet.ReadCellsAsync(sheetName, category.AmountColumn, 1, 1, ct);
            if (!TotalRange.TryGetLastRow(First(totalFormula), category.AmountLetter, out var lastRow))
            {
                return new AddSpendResult(AddSpendStatus.TotalFormulaUnexpected, sheetName, category);
            }

            var amounts = await sheet.ReadCellsAsync(sheetName, category.AmountColumn, TotalRange.FirstRow, lastRow, ct);
            var descriptions = category.DescriptionColumn is { } descriptionColumn
                ? await sheet.ReadCellsAsync(sheetName, descriptionColumn, TotalRange.FirstRow, lastRow, ct)
                : null;

            var backgrounds = await sheet.ReadBackgroundsAsync(sheetName, category.AmountColumn, TotalRange.FirstRow, lastRow, ct);

            row = NextFreeRow(amounts, descriptions, backgrounds);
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
            await sheet.WriteSpendAsync(sheetName, row, category.AmountColumn, amount, category.DescriptionColumn, note, ct);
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
            // The outcome of the write is not known. Look at the cell to find out.
            var status = await CheckUnclearWriteAsync(sheetName, category.AmountColumn, row, amount, ct);
            if (status != AddSpendStatus.Saved)
            {
                return new AddSpendResult(status, sheetName, category);
            }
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
    private static string? CleanDescription(string? description)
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

    private static string First(IReadOnlyList<string> cells) => cells.Count > 0 ? cells[0] : "";

    /// <summary>
    /// The row below the last used row, so a new payment always goes to the bottom of the column. A row is
    /// used when its amount cell holds anything (a formula or text too), when its description is filled
    /// (a payment with no amount yet), or when its amount cell has a regular payment's color, even empty.
    /// </summary>
    private static int NextFreeRow(IReadOnlyList<string> amounts, IReadOnlyList<string>? descriptions, IReadOnlyList<string> backgrounds)
    {
        for (var index = amounts.Count - 1; index >= 0; index--)
        {
            if (!string.IsNullOrWhiteSpace(amounts[index])
                || (descriptions is not null && index < descriptions.Count && !string.IsNullOrWhiteSpace(descriptions[index]))
                || (index < backgrounds.Count && SheetLayout.IsRegularPaymentColor(backgrounds[index])))
            {
                return TotalRange.FirstRow + index + 1;
            }
        }

        return TotalRange.FirstRow;
    }

    private async Task<AddSpendStatus> CheckUnclearWriteAsync(string sheetName, int column, int row, decimal amount, CancellationToken ct)
    {
        string cell;
        try
        {
            cell = First(await sheet.ReadCellsAsync(sheetName, column, row, row, ct));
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
