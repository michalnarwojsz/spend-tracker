namespace SpendTracker.Core;

/// <summary>The text shown to the user on the landing screen.</summary>
public static class MonthMessages
{
    public const string Checking = "Checking the spreadsheet…";
    public const string TapToOpen = "Tap to open in Google Sheets";
    public const string CurrentSheetMissing = "This sheet does not exist yet";
    public const string NoMonthSheets = "The spreadsheet has no month sheet to copy.";
    public const string Creating = "Creating…";
    public const string NoSheetsApp = "No app on this phone can open the spreadsheet.";

    public const string CurrentMonth = "Current month";
    public const string PastMonth = "Past month";
    public const string FutureMonth = "Coming month";

    /// <summary>The small line above the name of the shown month's sheet.</summary>
    public static string Caption(DateOnly shownMonth, DateOnly currentMonth)
        => shownMonth == currentMonth ? CurrentMonth
            : shownMonth < currentMonth ? PastMonth
            : FutureMonth;

    /// <summary>The line under the name of the current month's sheet.</summary>
    public static string Hint(MonthOverview overview) => Hint(overview, overview.CurrentSheetId is not null);

    /// <summary>The line under the name of the shown month's sheet.</summary>
    public static string Hint(MonthOverview overview, bool sheetExists) => overview.Status switch
    {
        MonthOverviewStatus.Ok when !sheetExists => CurrentSheetMissing,
        MonthOverviewStatus.Ok => TapToOpen,
        MonthOverviewStatus.NoAccess => "The app has no access to the spreadsheet",
        _ => "Could not reach the spreadsheet",
    };

    public static string CreateButton(string? nextSheetName)
        => nextSheetName is null ? "Create next month's sheet" : $"Create sheet {nextSheetName}";

    public static string ConfirmCreate(string nextSheetName, string latestSheetName)
        => $"Sheet \"{nextSheetName}\" will be made as a copy of \"{latestSheetName}\". "
           + "Regular payments stay. All other amounts are removed from the copy.";

    public static string For(CreateMonthResult result)
    {
        var name = result.NewSheetName;
        return result.Status switch
        {
            CreateMonthStatus.Created => $"Sheet \"{name}\" was created.",
            CreateMonthStatus.NoMonthSheets => NoMonthSheets + " Nothing was created.",
            CreateMonthStatus.Outdated => "The spreadsheet has changed. Nothing was created. Check the name and try again.",
            CreateMonthStatus.TotalFormulaUnexpected
                => $"Cell {result.Cell} in \"{result.SourceSheetName}\" is not a SUM of its column from row 4. Nothing was created.",
            CreateMonthStatus.UnknownColor
                => $"Cell {result.Cell} in \"{result.SourceSheetName}\" has a background color the app does not know. Nothing was created.",
            CreateMonthStatus.NoAccess => "The app has no access to the spreadsheet. Nothing was created.",
            CreateMonthStatus.Failed => "Could not reach the spreadsheet. Nothing was created. Try again.",
            _ => $"Not sure if sheet \"{name}\" was created. Check the spreadsheet before trying again.",
        };
    }
}
