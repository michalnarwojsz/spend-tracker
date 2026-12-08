namespace SpendTracker.Core;

/// <summary>What happened to a spend typed in the pop-up.</summary>
public enum QueueStatus
{
    /// <summary>Kept on the phone. It goes to the spreadsheet in the background.</summary>
    Queued,

    /// <summary>The typed text is not an acceptable amount. Nothing was kept.</summary>
    InvalidAmount,
}

public sealed record QueueResult(QueueStatus Status, PendingSpend? Entry = null);

/// <summary>What one round of sending did.</summary>
/// <param name="Sent">The entries that are now in the spreadsheet, with their results.</param>
/// <param name="NewProblems">Entries that need the user and did not need them, or not for this reason, before this round.</param>
/// <param name="RetryLater">True when the spreadsheet could not be reached, so entries are still waiting.</param>
public sealed record SendReport(
    IReadOnlyList<AddSpendResult> Sent,
    IReadOnlyList<PendingSpend> NewProblems,
    bool RetryLater);

/// <summary>
/// Keeps spends on the phone the moment they are typed and sends them to the spreadsheet later.
/// Each entry keeps the month sheet of the moment it was typed, so a spend typed on 31 December and sent on
/// 2 January still goes to "XII 2026". An entry whose send may or may not have reached the spreadsheet is never
/// sent again by itself: that could add the same amount twice. The user decides.
/// </summary>
public sealed class SpendQueue(IPendingSpendStore store, TimeProvider clock)
{
    public IReadOnlyList<PendingSpend> Entries => store.All();

    /// <summary>Keeps a typed spend on the phone. Needs no network and is quick enough for the screen thread.</summary>
    public QueueResult Enqueue(SpendCategory category, string? amountText, string? description)
    {
        if (!AmountParser.TryParse(amountText, out var amount))
        {
            return new QueueResult(QueueStatus.InvalidAmount);
        }

        var now = clock.GetLocalNow();
        var entry = new PendingSpend(
            Guid.NewGuid(),
            MonthSheetName.For(DateOnly.FromDateTime(now.DateTime)),
            category.Header,
            amount,
            category.HasDescription ? AddSpendService.CleanDescription(description) : null,
            now);
        store.Add(entry);
        return new QueueResult(QueueStatus.Queued, entry);
    }

    /// <summary>
    /// Puts an entry that needs the user back in line. For an unclear one, the user has checked that it
    /// is not in the spreadsheet.
    /// </summary>
    public PendingSpend? SendAgain(Guid id)
        => store.Update(id, entry => entry.NeedsAttention ? entry with { State = PendingState.Waiting } : entry);

    /// <summary>Removes an entry. An entry that is being sent right now stays.</summary>
    /// <returns>True when the entry is gone.</returns>
    public bool Remove(Guid id)
        => store.Update(id, entry => entry.State == PendingState.Sending ? entry : null) is null;

    /// <summary>True when some entry can be sent now: waiting, or blocked and worth another try.</summary>
    public bool HasWorkToSend => store.All().Any(entry => entry.State is PendingState.Waiting or PendingState.Blocked);

    /// <summary>
    /// Sends the waiting and blocked entries, the oldest first. Only one send may run at a time; the caller
    /// makes sure of that.
    /// </summary>
    public async Task<SendReport> SendAsync(AddSpendService addSpend, CancellationToken ct)
    {
        var sent = new List<AddSpendResult>();
        var problems = new List<PendingSpend>();

        // An entry still marked as being sent was cut off in an earlier round, for example when the app was
        // stopped. Whether it reached the spreadsheet is not known.
        foreach (var stale in store.All().Where(entry => entry.State == PendingState.Sending))
        {
            if (store.Update(stale.Id, entry => entry.State == PendingState.Sending
                    ? entry with { State = PendingState.Unclear, Problem = AddSpendStatus.Unknown }
                    : entry) is { State: PendingState.Unclear } unclear)
            {
                problems.Add(unclear);
            }
        }

        foreach (var candidate in store.All().Where(entry => entry.State is PendingState.Waiting or PendingState.Blocked))
        {
            // Taken in one step, so an entry removed in the meantime is not sent.
            var before = candidate;
            var entry = store.Update(candidate.Id, current =>
            {
                before = current;
                return current.State is PendingState.Waiting or PendingState.Blocked
                    ? current with { State = PendingState.Sending }
                    : current;
            });
            if (entry is not { State: PendingState.Sending })
            {
                continue;
            }

            AddSpendResult result;
            if (entry.Category is not { } category)
            {
                result = new AddSpendResult(AddSpendStatus.HeaderUnexpected, entry.SheetName, SpendCategory.Daily);
            }
            else
            {
                try
                {
                    result = await addSpend.AddToSheetAsync(entry.SheetName, category, entry.Amount, entry.Description, ct);
                }
                catch (Exception)
                {
                    // Something unexpected after the entry was marked as being sent. A write may have happened.
                    result = new AddSpendResult(AddSpendStatus.Unknown, entry.SheetName, category);
                }
            }

            switch (result.Status)
            {
                case AddSpendStatus.Saved:
                    store.Update(entry.Id, _ => null);
                    sent.Add(result);
                    break;

                case AddSpendStatus.Failed or AddSpendStatus.NoAccess:
                    // Nothing was written. The connection or the access is the problem, so the rest would fail too.
                    store.Update(entry.Id, current => current with { State = PendingState.Waiting, Problem = result.Status });
                    return new SendReport(sent, problems, RetryLater: true);

                default:
                    var state = result.Status == AddSpendStatus.Unknown ? PendingState.Unclear : PendingState.Blocked;
                    var after = store.Update(entry.Id, current => current with { State = state, Problem = result.Status });
                    if (after is not null && (before.State != after.State || before.Problem != after.Problem))
                    {
                        problems.Add(after);
                    }

                    break;
            }
        }

        return new SendReport(sent, problems, RetryLater: false);
    }
}
