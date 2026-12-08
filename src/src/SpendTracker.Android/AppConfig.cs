using System.Text.Json;
using Android.Content;
using SpendTracker.Core;
using SpendTracker.GoogleSheets;

namespace SpendTracker.Android;

/// <summary>
/// The services of the app, built once from the two private files packed into it.
/// </summary>
internal sealed class AppConfig
{
    private const string SettingsFile = "appsettings.json";
    private const string KeyFile = "service-account.json";

    private static readonly Lock s_lock = new();
    private static AppConfig? s_instance;

    private AppConfig(GoogleSpreadsheet spreadsheet)
    {
        SpreadsheetId = spreadsheet.Id;
        SpendSheet = new GoogleSpendSheet(spreadsheet);
        AddSpend = new AddSpendService(SpendSheet, TimeProvider.System);
        Months = new MonthSheetsService(new GoogleMonthSheets(spreadsheet), TimeProvider.System);
        Payments = new RegularPaymentsService(new GoogleRegularPayments(spreadsheet), TimeProvider.System);
    }

    public string SpreadsheetId { get; }

    public ISpendSheet SpendSheet { get; }

    public AddSpendService AddSpend { get; }

    public MonthSheetsService Months { get; }

    public RegularPaymentsService Payments { get; }

    /// <summary>Reads the private files on first use. Call it off the screen thread.</summary>
    public static AppConfig Get(Context context)
    {
        lock (s_lock)
        {
            return s_instance ??= Load(context);
        }
    }

    private static AppConfig Load(Context context)
    {
        var assets = context.Assets ?? throw new InvalidOperationException("The app has no assets.");

        string spreadsheetId;
        using (var settings = assets.Open(SettingsFile))
        using (var document = JsonDocument.Parse(settings))
        {
            spreadsheetId = document.RootElement.GetProperty("spreadsheetId").GetString()
                ?? throw new InvalidOperationException($"{SettingsFile} has no spreadsheet id.");
        }

        using var key = assets.Open(KeyFile);
        return new AppConfig(new GoogleSpreadsheet(key, spreadsheetId));
    }
}
