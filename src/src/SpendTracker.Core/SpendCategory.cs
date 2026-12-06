namespace SpendTracker.Core;

/// <summary>
/// A spending column the pop-up can add an amount to. Only columns with a header in row 3 are categories.
/// See docs/sheet-format.md, "Headers And Totals".
/// </summary>
/// <param name="Header">The text of the header cell in row 3. Also the name shown in the pop-up.</param>
/// <param name="AmountColumn">The column of the amounts. Its total is in row 1 of the same column.</param>
/// <param name="DescriptionColumn">The column of the descriptions, directly left of the amounts, or null when there is none.</param>
/// <param name="HeaderColumn">The column whose row 3 holds the header. For K;L and M;N it is above the description.</param>
public sealed record SpendCategory(string Header, int AmountColumn, int? DescriptionColumn, int HeaderColumn)
{
    /// <summary>The row with the headers.</summary>
    public const int HeaderRow = 3;

    public static SpendCategory Daily { get; } =
        new("Na życie (jedzenie+chemia)", SheetLayout.Daily, null, SheetLayout.Daily);

    public static SpendCategory Fuel { get; } =
        new("Paliwo", SheetLayout.Fuel, null, SheetLayout.Fuel);

    public static SpendCategory School { get; } =
        new("Szkoła", SheetLayout.School, SheetLayout.SchoolText, SheetLayout.School);

    public static SpendCategory Chess { get; } =
        new("Szachy", SheetLayout.Chess, SheetLayout.ChessText, SheetLayout.ChessText);

    public static SpendCategory Other { get; } =
        new("Ekstra (jednorazowe)", SheetLayout.Other, SheetLayout.OtherText, SheetLayout.OtherText);

    /// <summary>
    /// All categories in the order of their columns. The first one is the default.
    /// The pair I;J has no header and income (S;T) is not a spending, so neither is here.
    /// </summary>
    public static IReadOnlyList<SpendCategory> All { get; } = [Daily, Fuel, School, Chess, Other];

    public bool HasDescription => DescriptionColumn is not null;

    /// <summary>The cell that must hold <see cref="Header"/>, for example "K3".</summary>
    public string HeaderCell => $"{SheetLayout.Letter(HeaderColumn)}{HeaderRow}";

    public string AmountLetter => SheetLayout.Letter(AmountColumn);
}
