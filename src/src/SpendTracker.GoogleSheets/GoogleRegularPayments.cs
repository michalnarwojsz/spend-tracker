using System.Globalization;
using Google.Apis.Sheets.v4.Data;
using SpendTracker.Core;
using static Google.Apis.Sheets.v4.SpreadsheetsResource.ValuesResource;

namespace SpendTracker.GoogleSheets;

/// <summary>
/// The regular payment columns of a month sheet in a Google spreadsheet.
/// </summary>
public sealed class GoogleRegularPayments(GoogleSpreadsheet spreadsheet) : IRegularPaymentsSheet
{
    public Task<IReadOnlyList<IReadOnlyList<SheetCell>>> ReadColumnsAsync(string sheetName, int firstColumn, int lastColumn, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync<IReadOnlyList<IReadOnlyList<SheetCell>>>(async () =>
        {
            var service = spreadsheet.GetService();
            await spreadsheet.FindTabAsync(sheetName, ct);

            var request = service.Spreadsheets.Get(spreadsheet.Id);
            request.Ranges = new[] { GoogleSpreadsheet.Range(sheetName, SheetLayout.Letter(firstColumn), SheetLayout.Letter(lastColumn)) };
            request.Fields = "sheets.data.rowData.values(userEnteredValue,formattedValue,effectiveFormat.backgroundColor)";
            var response = await request.ExecuteAsync(ct);

            var width = lastColumn - firstColumn + 1;
            var result = new List<IReadOnlyList<SheetCell>>();
            var rows = response.Sheets is { Count: > 0 } sheets && sheets[0].Data is { Count: > 0 } data ? data[0].RowData : null;
            foreach (var row in rows ?? [])
            {
                // Google leaves out cells that have nothing to report, so every row starts as empty cells.
                var cells = new SheetCell[width];
                Array.Fill(cells, SheetCell.Empty);
                for (var index = 0; row?.Values is { } values && index < values.Count && index < width; index++)
                {
                    if (values[index] is { } cell)
                    {
                        cells[index] = new SheetCell(
                            Entered(cell.UserEnteredValue),
                            cell.FormattedValue ?? "",
                            cell.EffectiveFormat?.BackgroundColor is { } color ? GoogleSpreadsheet.Hex(color) : SheetLayout.NoColor);
                    }
                }

                result.Add(cells);
            }

            return result;
        });

    public Task WriteAmountAsync(string sheetName, int column, int row, decimal amount, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync<object?>(async () =>
        {
            var service = spreadsheet.GetService();
            await spreadsheet.FindTabAsync(sheetName, ct);

            var cell = $"{SheetLayout.Letter(column)}{row}";
            var body = new ValueRange { Values = [[amount]] };
            var update = service.Spreadsheets.Values.Update(body, spreadsheet.Id, GoogleSpreadsheet.Range(sheetName, cell, cell));
            update.ValueInputOption = UpdateRequest.ValueInputOptionEnum.RAW;
            await update.ExecuteAsync(ct);
            return null;
        });

    /// <summary>What was typed into the cell: a formula as text, a number in invariant format, or "" when empty.</summary>
    private static string Entered(ExtendedValue? value) => value switch
    {
        null => "",
        { FormulaValue: { } formula } => formula,
        // Sheets keeps about 15 digits of a number, which is what this conversion keeps too.
        { NumberValue: { } number } => ((decimal)number).ToString(CultureInfo.InvariantCulture),
        { StringValue: { } text } => text,
        { BoolValue: { } flag } => flag ? "TRUE" : "FALSE",
        _ => "",
    };
}
