using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

/// <summary>An in-memory spreadsheet for the "new month sheet" flow.</summary>
internal sealed class FakeMonthSheets : IMonthSheets
{
    internal sealed class Sheet
    {
        public string[] Totals { get; } = Enumerable.Repeat("", SheetLayout.ColumnCount).ToArray();

        /// <summary>Backgrounds that are not white, by (column, row).</summary>
        public Dictionary<(int Column, int Row), string> Backgrounds { get; } = new();
    }

    private readonly List<string> _order = [];

    public Dictionary<string, Sheet> Sheets { get; } = new();

    /// <summary>Every copy that reached the spreadsheet, whatever was reported afterwards.</summary>
    public List<(string Source, string NewTitle, IReadOnlyList<CellBlock> Blocks)> Copies { get; } = [];

    public bool DenyAccess { get; set; }
    public bool FailReads { get; set; }
    public bool FailCopyBeforeStoring { get; set; }
    public bool FailCopyAfterStoring { get; set; }
    public bool FailListAfterCopy { get; set; }

    private int _copyAttempts;

    /// <summary>Adds a sheet at the front with the totals of a normal month sheet.</summary>
    public Sheet AddMonth(string name, int lastRow = 97)
    {
        var sheet = AddSheet(name);
        foreach (var column in new[] { SheetLayout.Daily, SheetLayout.Fuel, SheetLayout.School, SheetLayout.Regular, SheetLayout.Chess, SheetLayout.Other })
        {
            var letter = SheetLayout.Letter(column);
            sheet.Totals[column] = $"=SUM({letter}4:{letter}{lastRow})";
        }

        sheet.Totals[SheetLayout.Income] = "=SUM(T4:T17)";
        return sheet;
    }

    public Sheet AddSheet(string name)
    {
        var sheet = new Sheet();
        Sheets[name] = sheet;
        _order.Insert(0, name);
        return sheet;
    }

    public Task<IReadOnlyList<SheetTab>> ListTabsAsync(CancellationToken ct)
    {
        ThrowIfBroken();
        if (FailListAfterCopy && _copyAttempts > 0)
        {
            throw new SheetUnavailableException(new IOException("no network"));
        }

        return Task.FromResult<IReadOnlyList<SheetTab>>(
            _order.Select((title, index) => new SheetTab(title, IdOf(title), index)).ToList());
    }

    public Task<IReadOnlyList<string>> ReadTotalsRowAsync(string sheetName, CancellationToken ct)
    {
        ThrowIfBroken();
        return Task.FromResult<IReadOnlyList<string>>(GetSheet(sheetName).Totals);
    }

    public Task<IReadOnlyList<string>> ReadBackgroundsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct)
    {
        ThrowIfBroken();
        var sheet = GetSheet(sheetName);
        var result = new List<string>();
        for (var row = firstRow; row <= lastRow; row++)
        {
            result.Add(sheet.Backgrounds.GetValueOrDefault((column, row), SheetLayout.NoColor));
        }

        return Task.FromResult<IReadOnlyList<string>>(result);
    }

    public Task CreateCopyAsync(SheetTab source, string newTitle, IReadOnlyList<CellBlock> blocksToClear, CancellationToken ct)
    {
        _copyAttempts++;
        if (DenyAccess)
        {
            throw new SheetAccessDeniedException(new InvalidOperationException("denied"));
        }

        if (FailCopyBeforeStoring)
        {
            throw new SheetUnavailableException(new IOException("no network"));
        }

        GetSheet(source.Title);
        Sheets[newTitle] = new Sheet();
        _order.Insert(source.Index, newTitle);
        Copies.Add((source.Title, newTitle, blocksToClear));
        if (FailCopyAfterStoring)
        {
            throw new SheetUnavailableException(new IOException("connection dropped"));
        }

        return Task.CompletedTask;
    }

    public static int IdOf(string title) => Math.Abs(title.GetHashCode(StringComparison.Ordinal) % 100000) + 1;

    private void ThrowIfBroken()
    {
        if (DenyAccess)
        {
            throw new SheetAccessDeniedException(new InvalidOperationException("denied"));
        }

        if (FailReads)
        {
            throw new SheetUnavailableException(new IOException("no network"));
        }
    }

    private Sheet GetSheet(string name)
        => Sheets.TryGetValue(name, out var sheet) ? sheet : throw new SheetNotFoundException(name);
}
