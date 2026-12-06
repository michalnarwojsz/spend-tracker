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
        => GoogleSpreadsheet.GuardAsync(() => spreadsheet.ReadColumnsAsync(sheetName, firstColumn, lastColumn, ct));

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
}
