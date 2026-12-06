using System.Globalization;
using System.Text.RegularExpressions;

namespace SpendTracker.Core;

/// <summary>
/// Reads an amount typed by the user. Accepts a comma or a dot as the decimal mark,
/// at most two decimal places, and only values greater than zero (or zero too, where
/// that is asked for). Anything else is refused, so a typed text is never read as a different number.
/// </summary>
public static partial class AmountParser
{
    [GeneratedRegex(@"^\d{1,7}([.,]\d{1,2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex AmountShape();

    public static bool TryParse(string? text, out decimal amount) => TryParse(text, allowZero: false, out amount);

    /// <param name="allowZero">True where zero is a real answer, for example a regular payment with nothing to pay this month.</param>
    public static bool TryParse(string? text, bool allowZero, out decimal amount)
    {
        amount = 0m;
        if (text is null)
        {
            return false;
        }

        var trimmed = text.Trim();
        if (!AmountShape().IsMatch(trimmed))
        {
            return false;
        }

        var parsed = decimal.Parse(trimmed.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        if (parsed == 0m && !allowZero)
        {
            return false;
        }

        amount = parsed;
        return true;
    }
}
