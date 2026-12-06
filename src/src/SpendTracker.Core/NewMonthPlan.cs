namespace SpendTracker.Core;

/// <summary>
/// Decides which cells of a copied month sheet must be emptied to make it a fresh month.
/// </summary>
public static class NewMonthPlan
{
    /// <summary>
    /// The cells to empty in a pair of columns that can hold regular payments (G;H and I;J).
    /// The background of the amount cell decides:
    /// an automatic payment stays as it is, a manual payment loses its amount only,
    /// and a row with no color loses both its amount and its description.
    /// </summary>
    /// <param name="textColumn">The column with the descriptions.</param>
    /// <param name="amountColumn">The column with the amounts.</param>
    /// <param name="firstRow">The row of the first item in <paramref name="amountBackgrounds"/>.</param>
    /// <param name="amountBackgrounds">The background of each amount cell, written like "#fff2cc".</param>
    /// <param name="blocks">The blocks to empty, with rows next to each other joined into one block.</param>
    /// <param name="unknownColorRow">The first row with a background that is none of the known ones.</param>
    /// <returns>False when a background is not known. Nothing may be emptied then.</returns>
    public static bool TryForPayments(
        int textColumn,
        int amountColumn,
        int firstRow,
        IReadOnlyList<string> amountBackgrounds,
        out IReadOnlyList<CellBlock> blocks,
        out int unknownColorRow)
    {
        var result = new List<CellBlock>();
        blocks = result;
        unknownColorRow = 0;

        for (var index = 0; index < amountBackgrounds.Count; index++)
        {
            var row = firstRow + index;
            var background = amountBackgrounds[index].ToLowerInvariant();
            switch (background)
            {
                case SheetLayout.AutomaticPaymentColor:
                    break;
                case SheetLayout.ManualPaymentColor:
                    Add(result, new CellBlock(amountColumn, amountColumn, row, row));
                    break;
                case SheetLayout.NoColor:
                    Add(result, new CellBlock(textColumn, amountColumn, row, row));
                    break;
                default:
                    blocks = [];
                    unknownColorRow = row;
                    return false;
            }
        }

        return true;
    }

    /// <summary>Adds a one-row block, joining it with the block before it when that one ends right above it.</summary>
    private static void Add(List<CellBlock> blocks, CellBlock block)
    {
        if (blocks.Count > 0
            && blocks[^1] is var last
            && last.FirstColumn == block.FirstColumn
            && last.LastColumn == block.LastColumn
            && last.LastRow + 1 == block.FirstRow)
        {
            blocks[^1] = last with { LastRow = block.LastRow };
            return;
        }

        blocks.Add(block);
    }
}
