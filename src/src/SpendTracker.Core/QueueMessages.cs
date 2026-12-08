using System.Globalization;

namespace SpendTracker.Core;

/// <summary>The text shown to the user about spends kept on the phone.</summary>
public static class QueueMessages
{
    // Polish style, written out so the text does not depend on the culture data of the device.
    private static readonly NumberFormatInfo PolishNumbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberGroupSizes = [3],
    };

    public const string Title = "Waiting to be sent";
    public const string NotificationChannel = "Spends that need you";
    public const string SendAgain = "Send again";
    public const string TryAgain = "Try again";
    public const string Remove = "Remove";
    public const string Keep = "Keep";
    public const string StillSending = "It is being sent right now, so it was not removed.";
    public const string NotKept = "The phone could not store the amount. Nothing was saved. Try again.";

    /// <summary>The pop-up's answer. The spend is on the phone, not yet in the spreadsheet.</summary>
    public static string For(QueueResult result, int needAttention = 0)
    {
        switch (result.Status)
        {
            case QueueStatus.InvalidAmount:
                return "Enter an amount greater than zero, with at most two decimal places.";
            case QueueStatus.InvalidPartAmount:
                return $"Split part {result.PartIndex + 1}: enter an amount greater than zero, with at most two decimal places.";
            case QueueStatus.PartsExceedTotal:
                return $"The split parts are {Money(-(result.Split?.Remainder ?? 0m))} more than the bill. Nothing was saved.";
        }

        var saved = string.Join(", ", result.Entries.Select(entry => $"{Money(entry.Amount)} for {entry.CategoryHeader}"));
        var text = result.Entries.Count == 1
            ? $"Saved {saved}. It goes to the spreadsheet in the background."
            : $"Saved {saved}. They go to the spreadsheet in the background.";
        return needAttention > 0 ? $"{text} {Waiting(needAttention)}" : text;
    }

    /// <summary>
    /// The line under the split parts while they are typed: what stays in the bill's own category, or why it
    /// cannot be saved. Null when there is nothing to say yet, for example before the bill's amount is typed.
    /// </summary>
    public static string? Remainder(SplitCheck check, SpendCategory category) => check.Problem switch
    {
        SplitProblem.None when check.Remainder == 0m => $"Nothing stays in {category.Header}: the parts take all {Money(check.Total)}.",
        SplitProblem.None => $"Stays in {category.Header}: {Money(check.Remainder)} of {Money(check.Total)}",
        SplitProblem.PartsExceedTotal => $"The parts are {Money(-check.Remainder)} more than the bill of {Money(check.Total)}.",
        _ => null,
    };

    /// <summary>The question before an entry is removed from the phone.</summary>
    public static string ConfirmRemove(PendingSpend entry)
        => entry.State == PendingState.Unclear
            ? $"Remove {Money(entry.Amount)} for {entry.CategoryHeader} from the phone? Do this when the sheet already has it."
            : $"Remove {Money(entry.Amount)} for {entry.CategoryHeader} from the phone? It will not be sent.";

    /// <summary>A short note that some entries need the user.</summary>
    public static string Waiting(int needAttention)
        => needAttention == 1
            ? "1 earlier spend needs you: open the app."
            : $"{needAttention} earlier spends need you: open the app.";

    /// <summary>The first line of an entry in the list: amount, category and month.</summary>
    public static string Line(PendingSpend entry)
        => entry.Description is { Length: > 0 } description
            ? $"{Money(entry.Amount)} · {entry.CategoryHeader} · {description}"
            : $"{Money(entry.Amount)} · {entry.CategoryHeader}";

    /// <summary>The second line of an entry: its month sheet and where it stands.</summary>
    public static string State(PendingSpend entry) => $"{entry.SheetName} · {Reason(entry)}";

    /// <summary>The title of the notification about an entry.</summary>
    public static string NotificationTitle(PendingSpend entry)
        => entry.State == PendingState.Unclear
            ? $"Not sure if {Money(entry.Amount)} was saved"
            : $"{Money(entry.Amount)} for {entry.CategoryHeader} is waiting";

    /// <summary>The text of the notification and of the dialog about an entry.</summary>
    public static string Explain(PendingSpend entry) => entry.State switch
    {
        PendingState.Unclear
            => $"It is not known whether {Money(entry.Amount)} for {entry.CategoryHeader} reached \"{entry.SheetName}\". "
               + "Check the sheet. Send it again only if it is not there.",
        PendingState.Blocked => $"{Reason(entry)}. It is tried again every time the app sends.",
        PendingState.Sending when entry.Problem == AddSpendStatus.Unknown
            => $"The answer to sending {Money(entry.Amount)} for {entry.CategoryHeader} was lost. In a few minutes the app asks "
               + $"\"{entry.SheetName}\" whether it arrived, and sends it again only if it did not.",
        _ => $"{Money(entry.Amount)} for {entry.CategoryHeader} goes to \"{entry.SheetName}\" when there is a connection.",
    };

    private static string Reason(PendingSpend entry)
    {
        if (entry.State == PendingState.Sending)
        {
            // Sent without an answer: the app asks the spreadsheet whether it arrived, then saves or sends again.
            return entry.Problem == AddSpendStatus.Unknown ? "Checking that it arrived…" : "Sending…";
        }

        if (entry.State == PendingState.Unclear)
        {
            return "Not sure if it was saved";
        }

        var category = entry.Category;
        var letter = category?.AmountLetter ?? "?";
        return entry.Problem switch
        {
            null => "Waiting",
            AddSpendStatus.Failed => "Waiting for a connection",
            AddSpendStatus.NoAccess => "Waiting: the app has no access to the spreadsheet",
            AddSpendStatus.SheetMissing => $"Sheet \"{entry.SheetName}\" does not exist yet",
            AddSpendStatus.HeaderUnexpected when category is null => $"The app has no category \"{entry.CategoryHeader}\" any more",
            AddSpendStatus.HeaderUnexpected => $"Cell {category!.HeaderCell} is not \"{category.Header}\"",
            AddSpendStatus.TotalFormulaUnexpected => $"Cell {letter}1 is not a SUM of column {letter} from row 4",
            AddSpendStatus.ColumnFull => $"Column {letter} is full",
            _ => "Not sure if it was saved",
        };
    }

    private static string Money(decimal amount) => amount.ToString("N2", PolishNumbers) + " zł";
}
