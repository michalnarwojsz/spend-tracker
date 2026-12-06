using System.Globalization;

namespace SpendTracker.Core;

/// <summary>Builds the web address that opens the spreadsheet.</summary>
public static class SheetLink
{
    /// <param name="spreadsheetId">The id of the spreadsheet, taken from its web address.</param>
    /// <param name="sheetId">Google's id of the sheet to show first, or null to let Google choose.</param>
    public static string For(string spreadsheetId, int? sheetId)
    {
        var address = $"https://docs.google.com/spreadsheets/d/{Uri.EscapeDataString(spreadsheetId)}/edit";
        return sheetId is { } id ? address + "#gid=" + id.ToString(CultureInfo.InvariantCulture) : address;
    }
}
