namespace SpendTracker.Core;

public enum AddSpendStatus
{
    /// <summary>The amount is in the spreadsheet.</summary>
    Saved,

    /// <summary>The typed text is not an acceptable amount. Nothing was read or written.</summary>
    InvalidAmount,

    /// <summary>The sheet for the current month does not exist. Nothing was written.</summary>
    SheetMissing,

    /// <summary>The header cell of the category does not hold the category's header. Nothing was written.</summary>
    HeaderUnexpected,

    /// <summary>The total in row 1 is not a SUM of its own column from row 4. Nothing was written.</summary>
    TotalFormulaUnexpected,

    /// <summary>The last row counted by the total is already filled. Nothing was written.</summary>
    ColumnFull,

    /// <summary>The robot account has no access to the spreadsheet. Nothing was written.</summary>
    NoAccess,

    /// <summary>The spreadsheet could not be reached. Nothing was written.</summary>
    Failed,

    /// <summary>It is not known whether the amount was written.</summary>
    Unknown,
}

public sealed record AddSpendResult(
    AddSpendStatus Status,
    string SheetName,
    SpendCategory Category,
    decimal? Amount = null,
    decimal? CategoryTotal = null,
    int? Row = null);
