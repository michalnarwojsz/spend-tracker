using System.Globalization;
using Google.Apis.Sheets.v4.Data;
using SpendTracker.Core;
using static Google.Apis.Sheets.v4.SpreadsheetsResource.ValuesResource;

namespace SpendTracker.GoogleSheets;

/// <summary>
/// The sheets of a Google spreadsheet, for the "new month sheet" flow.
/// </summary>
public sealed class GoogleMonthSheets(GoogleSpreadsheet spreadsheet) : IMonthSheets
{
    public Task<IReadOnlyList<SheetTab>> ListTabsAsync(CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync(() => spreadsheet.ListTabsAsync(ct));

    public Task<IReadOnlyList<string>> ReadTotalsRowAsync(string sheetName, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync<IReadOnlyList<string>>(async () =>
        {
            var service = spreadsheet.GetService();
            await spreadsheet.FindTabAsync(sheetName, ct);

            var row = SheetLayout.TotalsRow;
            var lastColumn = SheetLayout.Letter(SheetLayout.ColumnCount - 1);
            var range = GoogleSpreadsheet.Range(sheetName, $"A{row}", $"{lastColumn}{row}");
            var request = service.Spreadsheets.Values.Get(spreadsheet.Id, range);
            request.ValueRenderOption = GetRequest.ValueRenderOptionEnum.FORMULA;
            var response = await request.ExecuteAsync(ct);

            // Google leaves out empty cells at the end, so the list is padded to the full length.
            var cells = new string[SheetLayout.ColumnCount];
            Array.Fill(cells, "");
            if (response.Values is { Count: > 0 } rows && rows[0] is { } values)
            {
                for (var index = 0; index < values.Count && index < cells.Length; index++)
                {
                    cells[index] = Convert.ToString(values[index], CultureInfo.InvariantCulture) ?? "";
                }
            }

            return cells;
        });

    public Task<IReadOnlyList<string>> ReadBackgroundsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync(() => spreadsheet.ReadBackgroundsAsync(sheetName, column, firstRow, lastRow, ct));

    public Task CreateCopyAsync(SheetTab source, string newTitle, IReadOnlyList<CellBlock> blocksToClear, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync<object?>(async () =>
        {
            var service = spreadsheet.GetService();
            var tabs = await spreadsheet.ListTabsAsync(ct);
            if (!tabs.Any(tab => tab.Id == source.Id && string.Equals(tab.Title, source.Title, StringComparison.Ordinal)))
            {
                throw new SheetNotFoundException(source.Title);
            }

            var newSheetId = UnusedSheetId(tabs);
            var requests = new List<Request>
            {
                new()
                {
                    DuplicateSheet = new DuplicateSheetRequest
                    {
                        SourceSheetId = source.Id,
                        InsertSheetIndex = source.Index,
                        NewSheetId = newSheetId,
                        NewSheetName = newTitle,
                    },
                },
            };

            foreach (var block in blocksToClear)
            {
                requests.Add(new Request
                {
                    // An update with no cells and only the value field named empties the values
                    // of the whole block and leaves the look of the cells as it is.
                    UpdateCells = new UpdateCellsRequest
                    {
                        Range = new GridRange
                        {
                            SheetId = newSheetId,
                            StartRowIndex = block.FirstRow - 1,
                            EndRowIndex = block.LastRow,
                            StartColumnIndex = block.FirstColumn,
                            EndColumnIndex = block.LastColumn + 1,
                        },
                        Fields = "userEnteredValue",
                    },
                });
            }

            // Google runs all requests of one call together: if one fails, none of them is applied.
            var body = new BatchUpdateSpreadsheetRequest { Requests = requests };
            await service.Spreadsheets.BatchUpdate(body, spreadsheet.Id).ExecuteAsync(ct);
            return null;
        });

    /// <summary>An id for the new sheet that no sheet of the spreadsheet has yet.</summary>
    private static int UnusedSheetId(IReadOnlyList<SheetTab> tabs)
    {
        var used = tabs.Select(tab => tab.Id).ToHashSet();
        int id;
        do
        {
            id = Random.Shared.Next(1, int.MaxValue);
        }
        while (used.Contains(id));

        return id;
    }
}
