using System.Globalization;

namespace SpendTracker.Core;

/// <summary>Builds and reads the name of a month sheet, for example "XII 2026".</summary>
public static class MonthSheetName
{
    private static readonly string[] RomanMonths =
        ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII"];

    public static string For(DateOnly date) => $"{RomanMonths[date.Month - 1]} {date.Year:D4}";

    /// <summary>
    /// Reads a sheet name written exactly as <see cref="For"/> writes it.
    /// Gives the first day of that month.
    /// </summary>
    public static bool TryParse(string? sheetName, out DateOnly month)
    {
        month = default;
        if (sheetName is null)
        {
            return false;
        }

        var parts = sheetName.Split(' ');
        if (parts.Length != 2 || parts[1].Length != 4 || !parts[1].All(char.IsAsciiDigit))
        {
            return false;
        }

        var monthIndex = Array.IndexOf(RomanMonths, parts[0]);
        var year = int.Parse(parts[1], CultureInfo.InvariantCulture);
        if (monthIndex < 0 || year < 1 || year > 9998)
        {
            return false;
        }

        month = new DateOnly(year, monthIndex + 1, 1);
        return true;
    }
}
