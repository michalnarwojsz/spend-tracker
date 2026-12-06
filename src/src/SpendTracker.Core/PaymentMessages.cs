using System.Globalization;

namespace SpendTracker.Core;

/// <summary>The text shown to the user in the regular payments part of the landing screen.</summary>
public static class PaymentMessages
{
    // Polish style, written out so the text does not depend on the culture data of the device.
    private static readonly NumberFormatInfo PolishNumbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberGroupSizes = [3],
    };

    public const string Title = "Regular payments";
    public const string AllPaid = "Everything is paid.";
    public const string NotPaid = "—";
    public const string NoPayments = "This sheet has no regular payments.";
    public const string AmountHint = "0,00";
    public const string StillSaving = "The previous amount is still being saved. Wait a moment and try again.";

    public static string Summary(RegularPaymentsResult result)
        => $"{result.Unpaid.Count()} to pay · {result.Paid.Count()} paid";

    public static string PaidHeader(int count) => $"Paid ({count})";

    /// <summary>The text shown in place of the list when the payments could not be read, or null when they were.</summary>
    public static string? Problem(RegularPaymentsResult result) => result.Status switch
    {
        RegularPaymentsStatus.Ok => null,
        RegularPaymentsStatus.SheetMissing => $"Sheet \"{result.SheetName}\" does not exist yet.",
        RegularPaymentsStatus.TotalFormulaUnexpected
            => $"Cell {result.Cell} in \"{result.SheetName}\" is not a SUM of its column from row 4, so the payments cannot be listed.",
        RegularPaymentsStatus.NoAccess => "The app has no access to the spreadsheet.",
        _ => "Could not reach the spreadsheet. Swipe down to try again.",
    };

    public static string For(PayResult result) => result.Status switch
    {
        PayStatus.Saved => $"Saved {Money(result.Amount)} for {result.Name}.",
        PayStatus.InvalidAmount => "Enter an amount with at most two decimal places.",
        PayStatus.SheetMissing => "The sheet does not exist any more. Nothing was saved.",
        PayStatus.NotCurrentMonth => "Only the current month can be changed. Nothing was saved.",
        PayStatus.Changed => $"\"{result.Name}\" has changed in the spreadsheet. Nothing was saved.",
        PayStatus.NoAccess => "The app has no access to the spreadsheet. Nothing was saved.",
        PayStatus.Failed => "Could not reach the spreadsheet. Nothing was saved. Try again.",
        _ => $"Not sure if the amount for \"{result.Name}\" was saved. Check the spreadsheet before trying again.",
    };

    private static string Money(decimal? amount) => (amount ?? 0m).ToString("N2", PolishNumbers) + " zł";
}
