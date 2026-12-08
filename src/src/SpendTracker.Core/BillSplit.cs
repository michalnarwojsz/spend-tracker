namespace SpendTracker.Core;

/// <summary>A part of a bill that goes to its own category, taken out of the bill's total.</summary>
/// <param name="Description">Kept only for a category with a description column.</param>
public sealed record SplitPart(SpendCategory Category, string? AmountText, string? Description);

public enum SplitProblem
{
    /// <summary>The total and every part are fine.</summary>
    None,

    /// <summary>The total is not an acceptable amount.</summary>
    InvalidTotal,

    /// <summary>A part is not an acceptable amount. <see cref="SplitCheck.PartIndex"/> says which.</summary>
    InvalidPart,

    /// <summary>The parts add up to more than the total.</summary>
    PartsExceedTotal,
}

/// <summary>What a bill comes to once its parts are taken out.</summary>
/// <param name="Remainder">What stays in the bill's own category. Zero when the parts take all of it.</param>
/// <param name="Parts">The amount of each part, in the order given.</param>
/// <param name="PartIndex">The part that is not an acceptable amount, counted from zero.</param>
public sealed record SplitCheck(
    SplitProblem Problem,
    decimal Total = 0m,
    decimal Remainder = 0m,
    IReadOnlyList<decimal>? Parts = null,
    int? PartIndex = null)
{
    public IReadOnlyList<decimal> Parts { get; init; } = Parts ?? [];
}

/// <summary>
/// Splits one bill: the whole amount is typed first, then parts that belong to other categories are taken
/// out of it. The parts may take all of the bill but not more.
/// </summary>
public static class BillSplit
{
    public static SplitCheck Check(string? totalText, IReadOnlyList<string?> partTexts)
    {
        if (!AmountParser.TryParse(totalText, out var total))
        {
            return new SplitCheck(SplitProblem.InvalidTotal);
        }

        var parts = new List<decimal>();
        for (var index = 0; index < partTexts.Count; index++)
        {
            if (!AmountParser.TryParse(partTexts[index], out var part))
            {
                return new SplitCheck(SplitProblem.InvalidPart, total, PartIndex: index);
            }

            parts.Add(part);
        }

        var remainder = total - parts.Sum();
        return remainder < 0m
            ? new SplitCheck(SplitProblem.PartsExceedTotal, total, remainder, parts)
            : new SplitCheck(SplitProblem.None, total, remainder, parts);
    }
}
