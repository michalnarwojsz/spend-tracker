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
    /// <summary>
    /// The key of the app's markers: developer metadata on the row of a written amount, not visible in the
    /// sheet. Its value is the id of the spend.
    /// </summary>
    private const string MarkerKey = "spendtracker.spend";

    /// <param name="serviceAccountJson">The key file of the service account. Read fully here; the caller may close it afterwards.</param>
    /// <param name="spreadsheetId">The id of the spreadsheet, taken from its web address.</param>
    public GoogleSpendSheet(Stream serviceAccountJson, string spreadsheetId)
        : this(new GoogleSpreadsheet(serviceAccountJson, spreadsheetId))
    {
    }

    public Task<IReadOnlyList<IReadOnlyList<SheetCell>>> ReadColumnsAsync(string sheetName, int firstColumn, int lastColumn, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync(() => spreadsheet.ReadColumnsAsync(sheetName, firstColumn, lastColumn, ct));

    public Task WriteSpendAsync(
        string sheetName, int row, int amountColumn, decimal amount, int? descriptionColumn, string? description, string? marker,
        CancellationToken ct)
    {
        var withDescription = !string.IsNullOrEmpty(description);
        if (withDescription && descriptionColumn != amountColumn - 1)
        {
            throw new ArgumentException("The description column must be directly left of the amount column.", nameof(descriptionColumn));
        }

        return GoogleSpreadsheet.GuardAsync<object?>(async () =>
        {
            var service = spreadsheet.GetService();

            // One call gives the sheet's id and the number format of the amount cell above. Read before anything
            // is written: if this fails, the cell stays empty and the caller finds that out.
            var (sheetId, numberFormat) = await ReadSheetIdAndFormatAboveAsync(sheetName, amountColumn, row, ct);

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
            var requests = new List<Request> { request };
            if (marker is not null)
            {
                // In the same request as the amount, and Google applies all of a request or none of it:
                // the marker is in the spreadsheet exactly when the amount is.
                requests.Add(new Request
                {
                    CreateDeveloperMetadata = new CreateDeveloperMetadataRequest
                    {
                        DeveloperMetadata = new DeveloperMetadata
                        {
                            MetadataKey = MarkerKey,
                            MetadataValue = marker,
                            Visibility = "DOCUMENT",
                            Location = new DeveloperMetadataLocation
                            {
                                DimensionRange = new DimensionRange
                                {
                                    SheetId = sheetId, Dimension = "ROWS", StartIndex = row - 1, EndIndex = row,
                                },
                            },
                        },
                    },
                });
            }

            var body = new BatchUpdateSpreadsheetRequest { Requests = requests };
            await service.Spreadsheets.BatchUpdate(body, spreadsheet.Id).ExecuteAsync(ct);
            return null;
        });
    }

    public Task<bool> HasMarkerAsync(string marker, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync(async () =>
        {
            var search = new SearchDeveloperMetadataRequest
            {
                DataFilters = [new DataFilter { DeveloperMetadataLookup = new DeveloperMetadataLookup { MetadataKey = MarkerKey, MetadataValue = marker } }],
            };
            var response = await spreadsheet.GetService().Spreadsheets.DeveloperMetadata.Search(search, spreadsheet.Id).ExecuteAsync(ct);
            return response.MatchedDeveloperMetadata is { Count: > 0 };
        });

    public Task RemoveMarkersAsync(CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync<object?>(async () =>
        {
            var request = new Request
            {
                DeleteDeveloperMetadata = new DeleteDeveloperMetadataRequest
                {
                    DataFilter = new DataFilter { DeveloperMetadataLookup = new DeveloperMetadataLookup { MetadataKey = MarkerKey } },
                },
            };
            var body = new BatchUpdateSpreadsheetRequest { Requests = [request] };
            await spreadsheet.GetService().Spreadsheets.BatchUpdate(body, spreadsheet.Id).ExecuteAsync(ct);
            return null;
        });

    public Task<decimal> ReadTotalAsync(string sheetName, int column, CancellationToken ct)
        => GoogleSpreadsheet.GuardAsync(async () =>
        {
            // No check that the sheet exists: the amount was written to it a moment ago, and if this read fails
            // the caller only loses the total.
            var service = spreadsheet.GetService();
            var request = service.Spreadsheets.Values.Get(spreadsheet.Id, Range(sheetName, column, column, 1, 1));
            request.ValueRenderOption = GetRequest.ValueRenderOptionEnum.UNFORMATTEDVALUE;
            var response = await request.ExecuteAsync(ct);

            var value = response.Values is { Count: > 0 } rows && rows[0] is { Count: > 0 } row ? row[0] : null;
            return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        });

    private static string Range(string sheetName, int firstColumn, int lastColumn, int firstRow, int lastRow)
        => GoogleSpreadsheet.Range(
            sheetName, $"{SheetLayout.Letter(firstColumn)}{firstRow}", $"{SheetLayout.Letter(lastColumn)}{lastRow}");

    /// <summary>
    /// Google's id of the sheet and the number format of the cell above <paramref name="row"/>, such as the currency
    /// look of an amount. The format is null for the first amount row or when the cell above has none.
    /// </summary>
    private async Task<(int SheetId, NumberFormat? NumberFormat)> ReadSheetIdAndFormatAboveAsync(
        string sheetName, int column, int row, CancellationToken ct)
    {
        var hasCellAbove = row > TotalRange.FirstRow;
        // The range is always on the sheet, so it also proves that the sheet still exists.
        var formatRow = hasCellAbove ? row - 1 : row;
        var response = await spreadsheet.GetRangeAsync(
            sheetName,
            Range(sheetName, column, column, formatRow, formatRow),
            "sheets(properties.sheetId,data.rowData.values.userEnteredFormat.numberFormat)",
            ct);

        var sheet = response.Sheets?.FirstOrDefault();
        var sheetId = sheet?.Properties?.SheetId
            ?? throw new InvalidOperationException($"Google gave no id for sheet \"{sheetName}\".");
        var numberFormat = hasCellAbove
            ? sheet.Data?.FirstOrDefault()?.RowData?.FirstOrDefault()?.Values?.FirstOrDefault()?.UserEnteredFormat?.NumberFormat
            : null;
        return (sheetId, numberFormat);
    }
}
