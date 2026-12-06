using System.Globalization;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;
using SpendTracker.Core;
using static Google.Apis.Sheets.v4.SpreadsheetsResource.ValuesResource;

namespace SpendTracker.GoogleSheets;

/// <summary>
/// The spending columns of a month sheet in a Google spreadsheet.
/// </summary>
public sealed class GoogleSpendSheet(GoogleSpreadsheet spreadsheet) : ISpendSheet
{
    /// <param name="serviceAccountJson">The key file of the service account. Read fully here; the caller may close it afterwards.</param>
    /// <param name="spreadsheetId">The id of the spreadsheet, taken from its web address.</param>
    public GoogleSpendSheet(Stream serviceAccountJson, string spreadsheetId)
        : this(new GoogleSpreadsheet(serviceAccountJson, spreadsheetId))
    {
    }

    public Task<IReadOnlyList<string>> ReadCellsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync<IReadOnlyList<string>>(async () =>
        {
            var service = spreadsheet.GetService();
            await spreadsheet.FindTabAsync(sheetName, ct);

            var request = service.Spreadsheets.Values.Get(spreadsheet.Id, Range(sheetName, column, column, firstRow, lastRow));
            request.ValueRenderOption = GetRequest.ValueRenderOptionEnum.FORMULA;
            var response = await request.ExecuteAsync(ct);

            // Google leaves out empty cells at the end, so the list is padded to the full length.
            var cells = new string[lastRow - firstRow + 1];
            Array.Fill(cells, "");
            var rows = response.Values;
            for (var index = 0; rows is not null && index < rows.Count && index < cells.Length; index++)
            {
                if (rows[index] is { Count: > 0 } row)
                {
                    cells[index] = Convert.ToString(row[0], CultureInfo.InvariantCulture) ?? "";
                }
            }

            return cells;
        });

    public Task<IReadOnlyList<string>> ReadBackgroundsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync(() => spreadsheet.ReadBackgroundsAsync(sheetName, column, firstRow, lastRow, ct));

    public Task WriteSpendAsync(
        string sheetName, int row, int amountColumn, decimal amount, int? descriptionColumn, string? description, CancellationToken ct)
    {
        var withDescription = !string.IsNullOrEmpty(description);
        if (withDescription && descriptionColumn != amountColumn - 1)
        {
            throw new ArgumentException("The description column must be directly left of the amount column.", nameof(descriptionColumn));
        }

        return GoogleSpreadsheet.GuardAsync<object?>(async () =>
        {
            var service = spreadsheet.GetService();
            var sheetId = (await spreadsheet.FindTabAsync(sheetName, ct)).Id;

            // Read before anything is written. If this fails, the cell stays empty and the caller finds that out.
            var numberFormat = row > TotalRange.FirstRow
                ? await ReadNumberFormatAsync(service, sheetName, amountColumn, row - 1, ct)
                : null;

            // A single payment: no background and no italic, whatever the cells had before.
            // Empty fields named in the mask below are cleared by Google.
            var amountCell = new CellData
            {
                UserEnteredValue = new ExtendedValue { NumberValue = (double)amount },
                UserEnteredFormat = new CellFormat { NumberFormat = numberFormat, TextFormat = new TextFormat { Italic = false } },
            };
            var cells = new List<CellData>();
            if (withDescription)
            {
                // A string value is kept as plain text, even when it starts with "=" or looks like a date.
                cells.Add(new CellData
                {
                    UserEnteredValue = new ExtendedValue { StringValue = description },
                    UserEnteredFormat = new CellFormat { TextFormat = new TextFormat { Italic = false } },
                });
            }

            cells.Add(amountCell);

            var fields = "userEnteredValue,userEnteredFormat.backgroundColor,userEnteredFormat.backgroundColorStyle,userEnteredFormat.textFormat.italic";
            if (numberFormat is not null)
            {
                // Only when there is one to copy: otherwise the cell keeps the number format it already has.
                fields += ",userEnteredFormat.numberFormat";
            }

            // The values and the look go in one request, so a written payment can never keep a regular payment's color.
            var firstColumn = withDescription ? amountColumn - 1 : amountColumn;
            var request = new Request
            {
                UpdateCells = new UpdateCellsRequest
                {
                    Range = new GridRange
                    {
                        SheetId = sheetId,
                        StartRowIndex = row - 1,
                        EndRowIndex = row,
                        StartColumnIndex = firstColumn,
                        EndColumnIndex = amountColumn + 1,
                    },
                    Rows = [new RowData { Values = cells }],
                    Fields = fields,
                },
            };
            var body = new BatchUpdateSpreadsheetRequest { Requests = [request] };
            await service.Spreadsheets.BatchUpdate(body, spreadsheet.Id).ExecuteAsync(ct);
            return null;
        });
    }

    public Task<decimal> ReadTotalAsync(string sheetName, int column, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync(async () =>
        {
            var service = spreadsheet.GetService();
            await spreadsheet.FindTabAsync(sheetName, ct);

            var request = service.Spreadsheets.Values.Get(spreadsheet.Id, Range(sheetName, column, column, 1, 1));
            request.ValueRenderOption = GetRequest.ValueRenderOptionEnum.UNFORMATTEDVALUE;
            var response = await request.ExecuteAsync(ct);

            var value = response.Values is { Count: > 0 } rows && rows[0] is { Count: > 0 } row ? row[0] : null;
            return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        });

    private static string Range(string sheetName, int firstColumn, int lastColumn, int firstRow, int lastRow)
        => GoogleSpreadsheet.Range(
            sheetName, $"{SheetLayout.Letter(firstColumn)}{firstRow}", $"{SheetLayout.Letter(lastColumn)}{lastRow}");

    /// <summary>The number format of one cell, such as the currency look of an amount, or null when it has none.</summary>
    private async Task<NumberFormat?> ReadNumberFormatAsync(SheetsService service, string sheetName, int column, int row, CancellationToken ct)
    {
        var get = service.Spreadsheets.Get(spreadsheet.Id);
        get.Ranges = new[] { Range(sheetName, column, column, row, row) };
        get.Fields = "sheets.data.rowData.values.userEnteredFormat.numberFormat";
        var response = await get.ExecuteAsync(ct);

        return response.Sheets?.FirstOrDefault()?.Data?.FirstOrDefault()?.RowData?.FirstOrDefault()
            ?.Values?.FirstOrDefault()?.UserEnteredFormat?.NumberFormat;
    }
}
