using System.Globalization;

namespace SpendTracker.Core;

/// <summary>One regular payment of a month sheet: a colored amount cell and the description next to it.</summary>
/// <param name="Name">The description, or the name of the cell when there is no description.</param>
/// <param name="Column">The column of the amount cell, counted from zero.</param>
/// <param name="Row">The row of the amount cell, counted from one.</param>
/// <param name="Automatic">True when the bank sends the payment by itself.</param>
/// <param name="Paid">True when the amount cell holds something.</param>
/// <param name="AmountShown">The amount as the spreadsheet shows it, or "" when not paid.</param>
/// <param name="Background">The background color of the amount cell, written like "#fce5cd".</param>
public sealed record RegularPayment(
    string Name,
    int Column,
    int Row,
    bool Automatic,
    bool Paid,
    string AmountShown,
    string Background);

public enum RegularPaymentsStatus
{
    /// <summary>The payments were read.</summary>
    Ok,

    /// <summary>The sheet for the current month does not exist.</summary>
    SheetMissing,

    /// <summary>A total in row 1 is not a SUM of its column from row 4, so the rows to read are not known.</summary>
    TotalFormulaUnexpected,

    /// <summary>The robot account has no access to the spreadsheet.</summary>
    NoAccess,

    /// <summary>The spreadsheet could not be reached.</summary>
    Failed,
}

/// <param name="Cell">The total cell that stopped the reading, for example "H1", when there is one.</param>
public sealed record RegularPaymentsResult(
    RegularPaymentsStatus Status,
    string SheetName,
    IReadOnlyList<RegularPayment> Payments,
    string? Cell = null)
{
    public IEnumerable<RegularPayment> Unpaid => Payments.Where(payment => !payment.Paid);

    public IEnumerable<RegularPayment> Paid => Payments.Where(payment => payment.Paid);

    /// <summary>True when both hold the same payments, so the screen need not be drawn again.</summary>
    public bool SameAs(RegularPaymentsResult? other)
        => other is not null
           && Status == other.Status
           && SheetName == other.SheetName
           && Cell == other.Cell
           && Payments.SequenceEqual(other.Payments);
}

public enum PayStatus
{
    /// <summary>The amount is in the spreadsheet.</summary>
    Saved,

    /// <summary>The typed text is not an acceptable amount. Nothing was read or written.</summary>
    InvalidAmount,

    /// <summary>The sheet does not exist any more. Nothing was written.</summary>
    SheetMissing,

    /// <summary>The cell is no longer the empty payment the user saw. Nothing was written.</summary>
    Changed,

    /// <summary>The sheet is not the one for today's month. Only that one can be changed. Nothing was written.</summary>
    NotCurrentMonth,

    /// <summary>The robot account has no access to the spreadsheet. Nothing was written.</summary>
    NoAccess,

    /// <summary>The spreadsheet could not be reached. Nothing was written.</summary>
    Failed,

    /// <summary>It is not known whether the amount was written.</summary>
    Unknown,
}

public sealed record PayResult(PayStatus Status, string Name, decimal? Amount = null);

/// <summary>
/// Lists the regular payments of a month sheet and, in the current month's sheet only, writes the amount
/// of one that is not paid yet.
/// Writes nothing when the cell is not the empty payment the user saw.
/// </summary>
public sealed class RegularPaymentsService(IRegularPaymentsSheet sheet, TimeProvider clock)
{
    /// <summary>The pairs of columns that hold regular payments, in the order they are listed.</summary>
    private static readonly (int Text, int Amount)[] PaymentColumns =
    [
        (SheetLayout.SchoolText, SheetLayout.School),
        (SheetLayout.RegularText, SheetLayout.Regular),
    ];

    private const int FirstColumn = SheetLayout.SchoolText;
    private const int LastColumn = SheetLayout.Regular;

    /// <summary>The name of the sheet for today's month. Only its payments can be changed.</summary>
    public string CurrentSheetName => MonthSheetName.For(DateOnly.FromDateTime(clock.GetLocalNow().DateTime));

    /// <summary>The regular payments of the current month's sheet.</summary>
    public Task<RegularPaymentsResult> GetAsync(CancellationToken ct) => GetAsync(CurrentSheetName, ct);

    /// <summary>The regular payments of the given month sheet.</summary>
    public async Task<RegularPaymentsResult> GetAsync(string sheetName, CancellationToken ct)
    {
        try
        {
            var rows = await sheet.ReadColumnsAsync(sheetName, FirstColumn, LastColumn, ct);
            var payments = new List<RegularPayment>();
            foreach (var (text, amount) in PaymentColumns)
            {
                if (!TryGetLastRow(rows, amount, out var lastRow))
                {
                    return new RegularPaymentsResult(
                        RegularPaymentsStatus.TotalFormulaUnexpected, sheetName, [], $"{SheetLayout.Letter(amount)}{SheetLayout.TotalsRow}");
                }

                for (var row = TotalRange.FirstRow; row <= lastRow; row++)
                {
                    if (ReadPayment(rows, text, amount, row) is { } payment)
                    {
                        payments.Add(payment);
                    }
                }
            }

            return new RegularPaymentsResult(RegularPaymentsStatus.Ok, sheetName, payments);
        }
        catch (SheetNotFoundException)
        {
            return new RegularPaymentsResult(RegularPaymentsStatus.SheetMissing, sheetName, []);
        }
        catch (SheetAccessDeniedException)
        {
            return new RegularPaymentsResult(RegularPaymentsStatus.NoAccess, sheetName, []);
        }
        catch (SheetUnavailableException)
        {
            return new RegularPaymentsResult(RegularPaymentsStatus.Failed, sheetName, []);
        }
    }

    /// <summary>Writes the amount of a payment that is not paid yet.</summary>
    /// <param name="sheetName">The sheet the payment was read from, so a change of month cannot move the write.</param>
    /// <param name="payment">The payment as the user saw it.</param>
    /// <param name="amountText">The typed amount. Zero is accepted, for a month with nothing to pay.</param>
    public async Task<PayResult> PayAsync(string sheetName, RegularPayment payment, string? amountText, CancellationToken ct)
    {
        if (!AmountParser.TryParse(amountText, allowZero: true, out var amount))
        {
            return new PayResult(PayStatus.InvalidAmount, payment.Name);
        }

        if (!string.Equals(sheetName, CurrentSheetName, StringComparison.Ordinal))
        {
            return new PayResult(PayStatus.NotCurrentMonth, payment.Name);
        }

        var text = PaymentColumns.First(pair => pair.Amount == payment.Column).Text;
        try
        {
            var rows = await sheet.ReadColumnsAsync(sheetName, FirstColumn, LastColumn, ct);
            // The same cell must still be a regular payment with the same description and no amount.
            if (!TryGetLastRow(rows, payment.Column, out var lastRow)
                || payment.Row > lastRow
                || ReadPayment(rows, text, payment.Column, payment.Row) is not { Paid: false } current
                || current.Name != payment.Name)
            {
                return new PayResult(PayStatus.Changed, payment.Name);
            }
        }
        catch (SheetNotFoundException)
        {
            return new PayResult(PayStatus.SheetMissing, payment.Name);
        }
        catch (SheetAccessDeniedException)
        {
            return new PayResult(PayStatus.NoAccess, payment.Name);
        }
        catch (SheetUnavailableException)
        {
            return new PayResult(PayStatus.Failed, payment.Name);
        }

        try
        {
            await sheet.WriteAmountAsync(sheetName, payment.Column, payment.Row, amount, ct);
        }
        catch (SheetNotFoundException)
        {
            return new PayResult(PayStatus.SheetMissing, payment.Name);
        }
        catch (SheetAccessDeniedException)
        {
            return new PayResult(PayStatus.NoAccess, payment.Name);
        }
        catch (SheetUnavailableException)
        {
            // The outcome of the write is not known. Look at the cell to find out.
            var status = await CheckUnclearWriteAsync(sheetName, payment, amount, ct);
            return new PayResult(status, payment.Name, status == PayStatus.Saved ? amount : null);
        }

        return new PayResult(PayStatus.Saved, payment.Name, amount);
    }

    private async Task<PayStatus> CheckUnclearWriteAsync(string sheetName, RegularPayment payment, decimal amount, CancellationToken ct)
    {
        string entered;
        try
        {
            var rows = await sheet.ReadColumnsAsync(sheetName, FirstColumn, LastColumn, ct);
            entered = CellAt(rows, payment.Column, payment.Row).Entered;
        }
        catch (Exception e) when (e is SheetNotFoundException or SheetAccessDeniedException or SheetUnavailableException)
        {
            return PayStatus.Unknown;
        }

        if (string.IsNullOrWhiteSpace(entered))
        {
            return PayStatus.Failed;
        }

        var holdsAmount = decimal.TryParse(entered, NumberStyles.Float, CultureInfo.InvariantCulture, out var stored)
                          && stored == amount;
        return holdsAmount ? PayStatus.Saved : PayStatus.Unknown;
    }

    /// <summary>The payment in the given row, or null when the amount cell has no regular payment color.</summary>
    private static RegularPayment? ReadPayment(IReadOnlyList<IReadOnlyList<SheetCell>> rows, int textColumn, int amountColumn, int row)
    {
        var amount = CellAt(rows, amountColumn, row);
        var automatic = amount.Background == SheetLayout.AutomaticPaymentColor;
        if (!automatic && amount.Background != SheetLayout.ManualPaymentColor)
        {
            return null;
        }

        var name = CellAt(rows, textColumn, row).Shown.Trim();
        var paid = !string.IsNullOrWhiteSpace(amount.Entered);
        return new RegularPayment(
            name.Length > 0 ? name : $"{SheetLayout.Letter(amountColumn)}{row}",
            amountColumn,
            row,
            automatic,
            paid,
            paid ? amount.Shown : "",
            amount.Background);
    }

    private static bool TryGetLastRow(IReadOnlyList<IReadOnlyList<SheetCell>> rows, int column, out int lastRow)
        => TotalRange.TryGetLastRow(CellAt(rows, column, SheetLayout.TotalsRow).Entered, SheetLayout.Letter(column), out lastRow);

    private static SheetCell CellAt(IReadOnlyList<IReadOnlyList<SheetCell>> rows, int column, int row)
    {
        var index = column - FirstColumn;
        return row - 1 < rows.Count && index < rows[row - 1].Count ? rows[row - 1][index] : SheetCell.Empty;
    }
}
