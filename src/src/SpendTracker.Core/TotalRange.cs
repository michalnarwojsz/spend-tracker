using System.Globalization;
using System.Text.RegularExpressions;

namespace SpendTracker.Core;

/// <summary>
/// Reads a total formula in row 1 to learn which rows of its column it counts.
/// The expected shape is "=SUM(B4:Bn)", with the letter of the column in place of B.
/// </summary>
public static partial class TotalRange
{
    /// <summary>The first row that holds an amount.</summary>
    public const int FirstRow = 4;

    // Spaces and "$" signs are removed before matching. "SUMA" is the Polish name of SUM.
    [GeneratedRegex(@"^=SUMA?\(([A-Z]{1,2})(\d{1,7}):([A-Z]{1,2})(\d{1,7})\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FormulaShape();

    /// <summary>Reads the total formula of column B.</summary>
    public static bool TryGetLastRow(string? b1Formula, out int lastRow)
        => TryGetLastRow(b1Formula, "B", out lastRow);

    /// <summary>Reads the total formula of the column with the given letter.</summary>
    public static bool TryGetLastRow(string? formula, string columnLetter, out int lastRow)
    {
        lastRow = 0;
        if (formula is null)
        {
            return false;
        }

        var compact = formula.Replace(" ", "").Replace("$", "");
        var match = FormulaShape().Match(compact);
        if (!match.Success
            || !string.Equals(match.Groups[1].Value, columnLetter, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(match.Groups[3].Value, columnLetter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var first = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var last = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
        if (first != FirstRow || last < FirstRow)
        {
            return false;
        }

        lastRow = last;
        return true;
    }
}
