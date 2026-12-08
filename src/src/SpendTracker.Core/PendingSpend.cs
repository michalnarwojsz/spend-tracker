using System.Text.Json.Serialization;

namespace SpendTracker.Core;

public enum PendingState
{
    /// <summary>Not sent yet. Sent at the next chance.</summary>
    Waiting,

    /// <summary>
    /// Its write was sent at <see cref="PendingSpend.SentAt"/> and the answer is not in yet. The write carries the
    /// entry's id as a marker, so the next send asks the spreadsheet whether it arrived: then it is saved, or sent again.
    /// </summary>
    Sending,

    /// <summary>The spreadsheet refused it for a reason the user can fix, such as a missing sheet. Tried again at every send.</summary>
    Blocked,

    /// <summary>
    /// Only for entries from the first version, which wrote no marker: it is not known whether it reached the
    /// spreadsheet. Never sent again unless the user says so. New entries never get this state.
    /// </summary>
    Unclear,
}

/// <summary>A spend typed in the pop-up and kept on the phone until it is in the spreadsheet.</summary>
/// <param name="SheetName">The month sheet of the moment it was typed, for example "XII 2026". It goes there, whenever it is sent.</param>
/// <param name="CategoryHeader">The header of the category, see <see cref="SpendCategory.Header"/>.</param>
/// <param name="Problem">Why the last send did not save it, or null when it was not tried yet.</param>
public sealed record PendingSpend(
    Guid Id,
    string SheetName,
    string CategoryHeader,
    decimal Amount,
    string? Description,
    DateTimeOffset CreatedAt,
    PendingState State = PendingState.Waiting,
    AddSpendStatus? Problem = null,
    DateTimeOffset? SentAt = null)
{
    /// <summary>The marker written with the amount, so the spreadsheet can say for certain whether it arrived.</summary>
    [JsonIgnore]
    public string Marker => Id.ToString("N");

    /// <summary>The category, or null when no category has this header any more.</summary>
    [JsonIgnore]
    public SpendCategory? Category => SpendCategory.All.FirstOrDefault(category => category.Header == CategoryHeader);

    /// <summary>True when the user has to look at it.</summary>
    [JsonIgnore]
    public bool NeedsAttention => State is PendingState.Blocked or PendingState.Unclear;
}

/// <summary>Where the pending spends are kept on the phone. Every method is safe to call from any thread.</summary>
public interface IPendingSpendStore
{
    /// <summary>All entries, the oldest first.</summary>
    IReadOnlyList<PendingSpend> All();

    void Add(PendingSpend entry);

    /// <summary>Adds several entries in one step: all of them are kept, or none is.</summary>
    void Add(IReadOnlyList<PendingSpend> entries);

    /// <summary>
    /// Changes one entry in a single step. <paramref name="change"/> gets the entry as stored and gives the
    /// new entry, the same entry to leave it, or null to remove it.
    /// </summary>
    /// <returns>The entry after the change, or null when it is gone (removed now or before).</returns>
    PendingSpend? Update(Guid id, Func<PendingSpend, PendingSpend?> change);
}
