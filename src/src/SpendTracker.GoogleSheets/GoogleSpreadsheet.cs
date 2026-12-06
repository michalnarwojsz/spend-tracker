using System.Globalization;
using System.Net;
using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;
using SpendTracker.Core;

namespace SpendTracker.GoogleSheets;

/// <summary>
/// One Google spreadsheet, reached with a service account key.
/// Shared by the parts of the app that read and write it.
/// </summary>
public sealed class GoogleSpreadsheet
{
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(15);

    private readonly string _serviceAccountJson;
    private readonly Lock _serviceLock = new();
    private SheetsService? _service;

    /// <param name="serviceAccountJson">The key file of the service account. Read fully here; the caller may close it afterwards.</param>
    /// <param name="spreadsheetId">The id of the spreadsheet, taken from its web address.</param>
    public GoogleSpreadsheet(Stream serviceAccountJson, string spreadsheetId)
    {
        using var reader = new StreamReader(serviceAccountJson);
        _serviceAccountJson = reader.ReadToEnd();
        Id = spreadsheetId;
    }

    /// <summary>The id of the spreadsheet, taken from its web address.</summary>
    public string Id { get; }

    internal SheetsService GetService()
    {
        lock (_serviceLock)
        {
            if (_service is not null)
            {
                return _service;
            }

            GoogleCredential credential;
            try
            {
                credential = CredentialFactory
                    .FromJson<ServiceAccountCredential>(_serviceAccountJson)
                    .ToGoogleCredential()
                    .CreateScoped(SheetsService.Scope.Spreadsheets);
            }
            catch (Exception e)
            {
                throw new SheetAccessDeniedException(e);
            }

            var service = new SheetsService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = "Spend Tracker",
            });
            service.HttpClient.Timeout = HttpTimeout;
            return _service = service;
        }
    }

    /// <summary>All sheets of the spreadsheet, in the order they are shown.</summary>
    internal async Task<IReadOnlyList<SheetTab>> ListTabsAsync(CancellationToken ct)
    {
        var request = GetService().Spreadsheets.Get(Id);
        request.Fields = "sheets.properties(sheetId,title,index)";
        var spreadsheet = await request.ExecuteAsync(ct);

        var tabs = new List<SheetTab>();
        foreach (var sheet in spreadsheet.Sheets ?? [])
        {
            if (sheet.Properties is { Title: { } title, SheetId: { } id } properties)
            {
                tabs.Add(new SheetTab(title, id, properties.Index ?? tabs.Count));
            }
        }

        return tabs;
    }

    /// <summary>Finds the sheet by its title. This is how a missing sheet is detected.</summary>
    internal async Task<SheetTab> FindTabAsync(string sheetName, CancellationToken ct)
    {
        var tabs = await ListTabsAsync(ct);
        return tabs.FirstOrDefault(tab => string.Equals(tab.Title, sheetName, StringComparison.Ordinal))
            ?? throw new SheetNotFoundException(sheetName);
    }

    /// <summary>
    /// Reads one range with spreadsheets.get, so the cells and their look come back in a single call.
    /// There is no separate check that the sheet exists: Google refuses a range on a missing sheet, and
    /// only then is the list of sheets read to tell a missing sheet from any other refusal.
    /// </summary>
    internal async Task<Spreadsheet> GetRangeAsync(string sheetName, string range, string fields, CancellationToken ct)
    {
        var request = GetService().Spreadsheets.Get(Id);
        request.Ranges = new[] { range };
        request.Fields = fields;
        try
        {
            return await request.ExecuteAsync(ct);
        }
        catch (GoogleApiException e) when (e.HttpStatusCode == HttpStatusCode.BadRequest)
        {
            // "Unable to parse range" is what Google answers for a sheet name it does not have.
            var tabs = await ListTabsAsync(ct);
            if (!tabs.Any(tab => string.Equals(tab.Title, sheetName, StringComparison.Ordinal)))
            {
                throw new SheetNotFoundException(sheetName);
            }

            throw;
        }
    }

    /// <summary>
    /// The cells of the given columns from row 1 down, in one call. Item 0 is row 1. Every row has
    /// lastColumn - firstColumn + 1 cells. Empty rows at the end may be left out.
    /// </summary>
    internal async Task<IReadOnlyList<IReadOnlyList<SheetCell>>> ReadColumnsAsync(string sheetName, int firstColumn, int lastColumn, CancellationToken ct)
    {
        var response = await GetRangeAsync(
            sheetName,
            Range(sheetName, SheetLayout.Letter(firstColumn), SheetLayout.Letter(lastColumn)),
            "sheets.data.rowData.values(userEnteredValue,formattedValue,effectiveFormat.backgroundColor)",
            ct);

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
                        cell.EffectiveFormat?.BackgroundColor is { } color ? Hex(color) : SheetLayout.NoColor);
                }
            }

            result.Add(cells);
        }

        return result;
    }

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

    /// <summary>
    /// The background color of each cell of one column, from <paramref name="firstRow"/> to <paramref name="lastRow"/>,
    /// written like "#fff2cc". A cell with no color gives <see cref="SheetLayout.NoColor"/>.
    /// </summary>
    internal async Task<IReadOnlyList<string>> ReadBackgroundsAsync(string sheetName, int column, int firstRow, int lastRow, CancellationToken ct)
    {
        await FindTabAsync(sheetName, ct);

        var letter = SheetLayout.Letter(column);
        var request = GetService().Spreadsheets.Get(Id);
        request.Ranges = new[] { Range(sheetName, $"{letter}{firstRow}", $"{letter}{lastRow}") };
        request.Fields = "sheets.data.rowData.values.effectiveFormat.backgroundColor";
        var response = await request.ExecuteAsync(ct);

        // Google leaves out rows and cells that have nothing to report, so the list starts as "no color".
        var colors = new string[lastRow - firstRow + 1];
        Array.Fill(colors, SheetLayout.NoColor);
        var rows = response.Sheets is { Count: > 0 } sheets && sheets[0].Data is { Count: > 0 } data ? data[0].RowData : null;
        for (var index = 0; rows is not null && index < rows.Count && index < colors.Length; index++)
        {
            if (rows[index]?.Values is { Count: > 0 } cells && cells[0]?.EffectiveFormat?.BackgroundColor is { } color)
            {
                colors[index] = Hex(color);
            }
        }

        return colors;
    }

    /// <summary>A range in the "A1" style, for example 'XII 2026'!B4:B97.</summary>
    internal static string Range(string sheetName, string firstCell, string lastCell)
        => $"'{sheetName.Replace("'", "''")}'!{firstCell}:{lastCell}";

    /// <summary>Google gives each part of a color as a number from 0 to 1, and leaves out parts that are 0.</summary>
    internal static string Hex(Color color)
    {
        return $"#{Part(color.Red):x2}{Part(color.Green):x2}{Part(color.Blue):x2}";

        static int Part(float? value) => (int)Math.Round(Math.Clamp(value ?? 0f, 0f, 1f) * 255f, MidpointRounding.AwayFromZero);
    }

    /// <summary>Turns every failure into one of the three exceptions the flows understand.</summary>
    internal static async Task<T> GuardAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception e) when (e is SheetNotFoundException or SheetAccessDeniedException or SheetUnavailableException)
        {
            throw;
        }
        // Google answers "not found" (404) for a document the robot account cannot see or that does not exist.
        catch (GoogleApiException e) when (e.HttpStatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            throw new SheetAccessDeniedException(e);
        }
        catch (TokenResponseException e)
        {
            // Google answered the sign-in of the robot account with a refusal, so no request was sent.
            throw new SheetAccessDeniedException(e);
        }
        catch (Exception e)
        {
            // Network errors, timeouts and anything unexpected.
            throw new SheetUnavailableException(e);
        }
    }
}
