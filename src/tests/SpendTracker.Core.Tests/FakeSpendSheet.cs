using System.Globalization;
using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

/// <summary>One sheet of the fake spreadsheet: cell text and background color by column and row.</summary>
internal sealed class FakeTab
{
    public Dictionary<(int Column, int Row), string> Cells { get; } = new();

    /// <summary>Background colors like "#fff2cc". A cell left out has no color.</summary>
    public Dictionary<(int Column, int Row), string> Backgrounds { get; } = new();

    public string this[int column, int row]
    {
        get => Cells.GetValueOrDefault((column, row), "");
        set => Cells[(column, row)] = value;
    }
}

/// <summary>An in-memory spreadsheet.</summary>
internal sealed class FakeSpendSheet : ISpendSheet
{
    public Dictionary<string, FakeTab> Sheets { get; } = new();

    /// <summary>Every write that reached the spreadsheet, whatever was reported afterwards.</summary>
    public List<(string Sheet, int Column, int Row, decimal Amount, string? Description)> Writes { get; } = [];

    /// <summary>The markers written with amounts, as the spreadsheet holds them.</summary>
    public HashSet<string> Markers { get; } = [];

    public int MarkerRemovals { get; private set; }

    public int ReadCount { get; private set; }
    public int WriteAttempts { get; private set; }

    public bool FailWriteAfterStoring { get; set; }
    public bool FailWriteBeforeStoring { get; set; }
    public bool StoreDifferentValueThenFail { get; set; }
    public bool FailReads { get; set; }
    public bool FailRereadAfterWrite { get; set; }
    public bool DenyAccess { get; set; }
    public bool FailTotalRead { get; set; }

    /// <summary>
    /// A month sheet with the header of every category in row 3 and every total in row 1 counting rows 4 to 97.
    /// <paramref name="b1"/> replaces the total of column B; null leaves B1 empty.
    /// </summary>
    public FakeTab AddSheet(string name, string? b1 = "=SUM(B4:B97)")
    {
        var tab = new FakeTab();
        foreach (var category in SpendCategory.All)
        {
            var letter = category.AmountLetter;
            tab[category.AmountColumn, 1] = $"=SUM({letter}4:{letter}97)";
            tab[category.HeaderColumn, SpendCategory.HeaderRow] = category.Header;
        }

        if (b1 is null)
        {
            tab.Cells.Remove((SheetLayout.Daily, 1));
        }
        else
        {
            tab[SheetLayout.Daily, 1] = b1;
        }

        Sheets[name] = tab;
        return tab;
    }

    public Task<IReadOnlyList<IReadOnlyList<SheetCell>>> ReadColumnsAsync(string sheetName, int firstColumn, int lastColumn, CancellationToken ct)
    {
        ReadCount++;
        if (DenyAccess)
        {
            throw new SheetAccessDeniedException(new InvalidOperationException("denied"));
        }

        if (FailReads || (FailRereadAfterWrite && WriteAttempts > 0))
        {
            throw new SheetUnavailableException(new IOException("no network"));
        }

        var tab = GetSheet(sheetName);
        // Like Google, rows after the last one with a value or a color are left out.
        var lastRow = tab.Cells.Keys.Concat(tab.Backgrounds.Keys)
            .Where(key => key.Column >= firstColumn && key.Column <= lastColumn)
            .Select(key => key.Row)
            .DefaultIfEmpty(0)
            .Max();

        var rows = new List<IReadOnlyList<SheetCell>>();
        for (var row = 1; row <= lastRow; row++)
        {
            var cells = new List<SheetCell>();
            for (var column = firstColumn; column <= lastColumn; column++)
            {
                var entered = tab[column, row];
                cells.Add(new SheetCell(entered, entered, tab.Backgrounds.GetValueOrDefault((column, row), SheetLayout.NoColor)));
            }

            rows.Add(cells);
        }

        return Task.FromResult<IReadOnlyList<IReadOnlyList<SheetCell>>>(rows);
    }

    public Task WriteSpendAsync(
        string sheetName, int row, int amountColumn, decimal amount, int? descriptionColumn, string? description, string? marker,
        CancellationToken ct)
    {
        WriteAttempts++;
        if (DenyAccess)
        {
            throw new SheetAccessDeniedException(new InvalidOperationException("denied"));
        }

        var tab = GetSheet(sheetName);
        if (FailWriteBeforeStoring)
        {
            throw new SheetUnavailableException(new IOException("no network"));
        }

        if (StoreDifferentValueThenFail)
        {
            tab[amountColumn, row] = "999";
            throw new SheetUnavailableException(new IOException("connection dropped"));
        }

        tab[amountColumn, row] = amount.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(description))
        {
            tab[descriptionColumn ?? throw new ArgumentException("No description column."), row] = description;
        }

        Writes.Add((sheetName, amountColumn, row, amount, description));
        if (marker is not null)
        {
            Markers.Add(marker);
        }

        if (FailWriteAfterStoring)
        {
            throw new SheetUnavailableException(new IOException("connection dropped"));
        }

        return Task.CompletedTask;
    }

    public Task<bool> HasMarkerAsync(string marker, CancellationToken ct)
    {
        if (DenyAccess)
        {
            throw new SheetAccessDeniedException(new InvalidOperationException("denied"));
        }

        if (FailReads)
        {
            throw new SheetUnavailableException(new IOException("no network"));
        }

        return Task.FromResult(Markers.Contains(marker));
    }

    public Task RemoveMarkersAsync(CancellationToken ct)
    {
        MarkerRemovals++;
        Markers.Clear();
        return Task.CompletedTask;
    }

    public Task<decimal> ReadTotalAsync(string sheetName, int column, CancellationToken ct)
    {
        if (FailTotalRead)
        {
            throw new SheetUnavailableException(new IOException("no network"));
        }

        return Task.FromResult(Total(sheetName, column));
    }

    public decimal Total(string sheetName, int column = SheetLayout.Daily)
        => GetSheet(sheetName).Cells
            .Where(cell => cell.Key.Column == column && cell.Key.Row >= 4)
            .Sum(cell => decimal.TryParse(cell.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0m);

    private FakeTab GetSheet(string sheetName)
        => Sheets.TryGetValue(sheetName, out var tab) ? tab : throw new SheetNotFoundException(sheetName);
}

/// <summary>A clock that always shows the same local time.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("fixed", now.Offset, "fixed", "fixed");
}
