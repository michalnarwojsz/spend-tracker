namespace SpendTracker.Core;

public enum MonthOverviewStatus
{
    /// <summary>The spreadsheet was read.</summary>
    Ok,

    /// <summary>The robot account has no access to the spreadsheet.</summary>
    NoAccess,

    /// <summary>The spreadsheet could not be reached.</summary>
    Failed,
}

/// <summary>One month sheet of the spreadsheet.</summary>
/// <param name="Month">The first day of the month the sheet is for.</param>
public sealed record MonthTab(string Name, int SheetId, DateOnly Month);

/// <summary>What the landing screen shows.</summary>
/// <param name="CurrentSheetName">The name of the sheet for today's month. Known even with no network.</param>
/// <param name="CurrentSheetId">Google's id of that sheet, or null when it does not exist or could not be read.</param>
/// <param name="LatestSheetName">The newest month sheet in the spreadsheet, or null when there is none.</param>
/// <param name="NextSheetName">The month after the newest month sheet, or null when there is none.</param>
/// <param name="Months">All month sheets of the spreadsheet, the oldest first.</param>
public sealed record MonthOverview(
    MonthOverviewStatus Status,
    string CurrentSheetName,
    int? CurrentSheetId = null,
    string? LatestSheetName = null,
    string? NextSheetName = null,
    IReadOnlyList<MonthTab>? Months = null)
{
    /// <summary>All month sheets of the spreadsheet, the oldest first. Empty when they could not be read.</summary>
    public IReadOnlyList<MonthTab> Months { get; init; } = Months ?? [];

    /// <summary>The month sheet for the given month, or null when the spreadsheet has none.</summary>
    public MonthTab? Find(DateOnly month) => Months.FirstOrDefault(tab => tab.Month == month);

    /// <summary>The closest month sheet before the given month, or null when there is none.</summary>
    public MonthTab? Before(DateOnly month) => Months.LastOrDefault(tab => tab.Month < month);

    /// <summary>The closest month sheet after the given month, or null when there is none.</summary>
    public MonthTab? After(DateOnly month) => Months.FirstOrDefault(tab => tab.Month > month);
}

public enum CreateMonthStatus
{
    /// <summary>The new sheet is in the spreadsheet, with the old values removed.</summary>
    Created,

    /// <summary>The spreadsheet has no month sheet to copy. Nothing was created.</summary>
    NoMonthSheets,

    /// <summary>The newest month sheet is not the one the user saw on the screen. Nothing was created.</summary>
    Outdated,

    /// <summary>A total in row 1 is not a SUM of its column from row 4. Nothing was created.</summary>
    TotalFormulaUnexpected,

    /// <summary>A payment cell has a background that is none of the known ones. Nothing was created.</summary>
    UnknownColor,

    /// <summary>The robot account has no access to the spreadsheet. Nothing was created.</summary>
    NoAccess,

    /// <summary>The spreadsheet could not be reached. Nothing was created.</summary>
    Failed,

    /// <summary>It is not known whether the sheet was created.</summary>
    Unknown,
}

/// <param name="Cell">The cell that stopped the work, for example "H1", when there is one.</param>
public sealed record CreateMonthResult(
    CreateMonthStatus Status,
    string? NewSheetName = null,
    string? SourceSheetName = null,
    string? Cell = null);

/// <summary>What creating the next month sheet would do. Nothing is changed by making a draft.</summary>
/// <param name="Problem">Why the sheet cannot be created, or null when it can.</param>
public sealed record NextMonthDraft(
    CreateMonthResult? Problem,
    SheetTab? Source = null,
    string? NewSheetName = null,
    IReadOnlyList<CellBlock>? BlocksToClear = null);

/// <summary>
/// Tells which month sheets exist and creates the sheet for the next month as a cleaned copy of the newest one.
/// Creates nothing when anything about the newest sheet is not as expected.
/// </summary>
public sealed class MonthSheetsService(IMonthSheets sheets, TimeProvider clock)
{
    /// <summary>The columns that are emptied from the first amount row to the end of their total.</summary>
    private static readonly (int First, int Last, int Total)[] ColumnsToEmpty =
    [
        (SheetLayout.Daily, SheetLayout.Daily, SheetLayout.Daily),
        (SheetLayout.Fuel, SheetLayout.Fuel, SheetLayout.Fuel),
        (SheetLayout.ChessText, SheetLayout.Chess, SheetLayout.Chess),
        (SheetLayout.OtherText, SheetLayout.Other, SheetLayout.Other),
        // Income keeps its labels, so only the amounts go.
        (SheetLayout.Income, SheetLayout.Income, SheetLayout.Income),
    ];

    /// <summary>The pairs of columns where regular payments stay.</summary>
    private static readonly (int Text, int Amount)[] PaymentColumns =
    [
        (SheetLayout.SchoolText, SheetLayout.School),
        (SheetLayout.RegularText, SheetLayout.Regular),
    ];

    /// <summary>The first day of today's month. Needs no network.</summary>
    public DateOnly CurrentMonth
    {
        get
        {
            var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            return new DateOnly(today.Year, today.Month, 1);
        }
    }

    /// <summary>The name of the sheet for today's month. Needs no network.</summary>
    public string CurrentSheetName => MonthSheetName.For(CurrentMonth);

    public async Task<MonthOverview> GetOverviewAsync(CancellationToken ct)
    {
        var currentName = CurrentSheetName;
        IReadOnlyList<SheetTab> tabs;
        try
        {
            tabs = await sheets.ListTabsAsync(ct);
        }
        catch (SheetAccessDeniedException)
        {
            return new MonthOverview(MonthOverviewStatus.NoAccess, currentName);
        }
        catch (SheetUnavailableException)
        {
            return new MonthOverview(MonthOverviewStatus.Failed, currentName);
        }

        var current = tabs.FirstOrDefault(tab => string.Equals(tab.Title, currentName, StringComparison.Ordinal));
        var latest = FindLatest(tabs);
        var months = new List<MonthTab>();
        foreach (var tab in tabs)
        {
            // Two sheets cannot have the same name, so every month is in the list once at most.
            if (MonthSheetName.TryParse(tab.Title, out var month))
            {
                months.Add(new MonthTab(tab.Title, tab.Id, month));
            }
        }

        return new MonthOverview(
            MonthOverviewStatus.Ok,
            currentName,
            current?.Id,
            latest?.Tab.Title,
            latest is null ? null : MonthSheetName.For(latest.Value.Month.AddMonths(1)),
            months.OrderBy(tab => tab.Month).ToList());
    }

    /// <summary>Works out what creating the next month sheet would do, without changing anything.</summary>
    public async Task<NextMonthDraft> DraftNextAsync(CancellationToken ct)
    {
        string? newName = null;
        string? sourceName = null;
        try
        {
            var tabs = await sheets.ListTabsAsync(ct);
            if (FindLatest(tabs) is not { } latest)
            {
                return Problem(CreateMonthStatus.NoMonthSheets);
            }

            var source = latest.Tab;
            sourceName = source.Title;
            newName = MonthSheetName.For(latest.Month.AddMonths(1));

            var totals = await sheets.ReadTotalsRowAsync(sourceName, ct);
            var blocks = new List<CellBlock>();

            foreach (var (first, last, total) in ColumnsToEmpty)
            {
                if (!TryGetLastRow(totals, total, out var lastRow))
                {
                    return Problem(CreateMonthStatus.TotalFormulaUnexpected, TotalCell(total));
                }

                blocks.Add(new CellBlock(first, last, TotalRange.FirstRow, lastRow));
            }

            foreach (var (text, amount) in PaymentColumns)
            {
                if (!TryGetLastRow(totals, amount, out var lastRow))
                {
                    return Problem(CreateMonthStatus.TotalFormulaUnexpected, TotalCell(amount));
                }

                var backgrounds = await sheets.ReadBackgroundsAsync(sourceName, amount, TotalRange.FirstRow, lastRow, ct);
                if (!NewMonthPlan.TryForPayments(text, amount, TotalRange.FirstRow, backgrounds, out var paymentBlocks, out var unknownRow))
                {
                    return Problem(CreateMonthStatus.UnknownColor, $"{SheetLayout.Letter(amount)}{unknownRow}");
                }

                blocks.AddRange(paymentBlocks);
            }

            return new NextMonthDraft(null, source, newName, blocks);
        }
        catch (SheetNotFoundException)
        {
            // The newest sheet was there a moment ago and is gone now.
            return Problem(CreateMonthStatus.Outdated);
        }
        catch (SheetAccessDeniedException)
        {
            return Problem(CreateMonthStatus.NoAccess);
        }
        catch (SheetUnavailableException)
        {
            return Problem(CreateMonthStatus.Failed);
        }

        NextMonthDraft Problem(CreateMonthStatus status, string? cell = null)
            => new(new CreateMonthResult(status, newName, sourceName, cell));
    }

    /// <summary>Creates the sheet for the month after the newest month sheet.</summary>
    /// <param name="expectedNewSheetName">
    /// The name the user agreed to. When the next sheet would get another name, nothing is created.
    /// </param>
    public async Task<CreateMonthResult> CreateNextAsync(string expectedNewSheetName, CancellationToken ct)
    {
        var draft = await DraftNextAsync(ct);
        if (draft.Problem is not null)
        {
            return draft.Problem;
        }

        var source = draft.Source!;
        var newName = draft.NewSheetName!;
        if (!string.Equals(newName, expectedNewSheetName, StringComparison.Ordinal))
        {
            return new CreateMonthResult(CreateMonthStatus.Outdated, newName, source.Title);
        }

        try
        {
            await sheets.CreateCopyAsync(source, newName, draft.BlocksToClear!, ct);
        }
        catch (SheetNotFoundException)
        {
            return new CreateMonthResult(CreateMonthStatus.Outdated, newName, source.Title);
        }
        catch (SheetAccessDeniedException)
        {
            return new CreateMonthResult(CreateMonthStatus.NoAccess, newName, source.Title);
        }
        catch (SheetUnavailableException)
        {
            // The outcome is not known. The copy and the clean-up happen together, so a sheet
            // with the new name means all of it was done.
            return new CreateMonthResult(await CheckUnclearCreateAsync(newName, ct), newName, source.Title);
        }

        return new CreateMonthResult(CreateMonthStatus.Created, newName, source.Title);
    }

    private async Task<CreateMonthStatus> CheckUnclearCreateAsync(string newName, CancellationToken ct)
    {
        try
        {
            var tabs = await sheets.ListTabsAsync(ct);
            return tabs.Any(tab => string.Equals(tab.Title, newName, StringComparison.Ordinal))
                ? CreateMonthStatus.Created
                : CreateMonthStatus.Failed;
        }
        catch (Exception e) when (e is SheetAccessDeniedException or SheetUnavailableException)
        {
            return CreateMonthStatus.Unknown;
        }
    }

    private static bool TryGetLastRow(IReadOnlyList<string> totals, int column, out int lastRow)
    {
        lastRow = 0;
        return column < totals.Count && TotalRange.TryGetLastRow(totals[column], SheetLayout.Letter(column), out lastRow);
    }

    private static string TotalCell(int column) => $"{SheetLayout.Letter(column)}{SheetLayout.TotalsRow}";

    /// <summary>The month sheet with the latest month. Sheets with other names are skipped.</summary>
    private static (SheetTab Tab, DateOnly Month)? FindLatest(IReadOnlyList<SheetTab> tabs)
    {
        (SheetTab Tab, DateOnly Month)? latest = null;
        foreach (var tab in tabs)
        {
            if (MonthSheetName.TryParse(tab.Title, out var month) && (latest is null || month > latest.Value.Month))
            {
                latest = (tab, month);
            }
        }

        return latest;
    }
}
