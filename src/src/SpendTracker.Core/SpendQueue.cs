namespace SpendTracker.Core;

/// <summary>What happened to a spend typed in the pop-up.</summary>
public enum QueueStatus
{
    /// <summary>Kept on the phone. It goes to the spreadsheet in the background.</summary>
    Queued,

    /// <summary>The typed text is not an acceptable amount. Nothing was kept.</summary>
    InvalidAmount,

    /// <summary>A part of a split bill is not an acceptable amount. Nothing was kept.</summary>
    InvalidPartAmount,

    /// <summary>The parts of a split bill add up to more than the bill. Nothing was kept.</summary>
    PartsExceedTotal,
}

/// <param name="Entries">Everything kept, in the order it is sent: the bill's own category first, then the parts.</param>
/// <param name="PartIndex">With <see cref="QueueStatus.InvalidPartAmount"/>: the part, counted from zero.</param>
public sealed record QueueResult(
    QueueStatus Status,
    IReadOnlyList<PendingSpend>? Entries = null,
    int? PartIndex = null,
    SplitCheck? Split = null)
{
    public IReadOnlyList<PendingSpend> Entries { get; init; } = Entries ?? [];

    /// <summary>The first entry kept, or null when nothing was kept.</summary>
    public PendingSpend? Entry => Entries.Count > 0 ? Entries[0] : null;
}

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
/// sent again before the spreadsheet has said, through the entry's marker, that it did not arrive.
/// </summary>
public sealed class SpendQueue(IPendingSpendStore store, TimeProvider clock)
{
    public IReadOnlyList<PendingSpend> Entries => store.All();

    /// <summary>Keeps a typed spend on the phone. Needs no network and is quick enough for the screen thread.</summary>
    public QueueResult Enqueue(SpendCategory category, string? amountText, string? description)
        => Enqueue(category, amountText, description, []);

    /// <summary>
    /// Keeps a split bill on the phone: <paramref name="amountText"/> is the whole bill, and each part is taken
    /// out of it and kept as its own spend in its own category. What is left stays in <paramref name="category"/>;
    /// when the parts take all of the bill, nothing is kept for it. All entries are kept together or none is,
    /// and all go to the same month sheet.
    /// </summary>
    public QueueResult Enqueue(SpendCategory category, string? amountText, string? description, IReadOnlyList<SplitPart> parts)
    {
        var split = BillSplit.Check(amountText, parts.Select(part => part.AmountText).ToList());
        switch (split.Problem)
        {
            case SplitProblem.InvalidTotal:
                return new QueueResult(QueueStatus.InvalidAmount, Split: split);
            case SplitProblem.InvalidPart:
                return new QueueResult(QueueStatus.InvalidPartAmount, PartIndex: split.PartIndex, Split: split);
            case SplitProblem.PartsExceedTotal:
                return new QueueResult(QueueStatus.PartsExceedTotal, Split: split);
        }

        // Taken once, so the parts of one bill can never land in two months.
        var now = clock.GetLocalNow();
        var sheetName = MonthSheetName.For(DateOnly.FromDateTime(now.DateTime));
        PendingSpend Entry(SpendCategory entryCategory, decimal amount, string? text)
            => new(Guid.NewGuid(), sheetName, entryCategory.Header, amount,
                entryCategory.HasDescription ? AddSpendService.CleanDescription(text) : null, now);

        var entries = new List<PendingSpend>();
        if (split.Remainder > 0m)
        {
            entries.Add(Entry(category, split.Remainder, description));
        }

        for (var index = 0; index < parts.Count; index++)
        {
            entries.Add(Entry(parts[index].Category, split.Parts[index], parts[index].Description));
        }

        store.Add(entries);
        return new QueueResult(QueueStatus.Queued, entries, Split: split);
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
    /// How long after a write whose answer was lost the spreadsheet is asked whether it arrived. A request can
    /// still be on its way inside Google for a while after the phone gave up waiting; asking too early could
    /// miss it, and sending again would then add the spend twice.
    /// </summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Settles entries whose write may have happened, then sends the waiting and blocked entries, the oldest
    /// first. Every write carries the entry's marker, so each entry ends up saved or not saved, never in doubt.
    /// Only one send may run at a time; the caller makes sure of that.
    /// </summary>
    public async Task<SendReport> SendAsync(ISpendSheet sheet, CancellationToken ct)
    {
        var addSpend = new AddSpendService(sheet, clock);
        var sent = new List<AddSpendResult>();
        var problems = new List<PendingSpend>();

        // 1. Entries whose write was sent without an answer. Nothing else is sent until each one is settled:
        //    a late write could land in the very row another send would pick.
        foreach (var entry in store.All().Where(entry => entry.State == PendingState.Sending))
        {
            if (entry.SentAt is not { } sentAt)
            {
                // From the first version, which wrote no marker. The user decides.
                if (store.Update(entry.Id, current => current with { State = PendingState.Unclear, Problem = AddSpendStatus.Unknown })
                    is { } unclear)
                {
                    problems.Add(unclear);
                }

                continue;
            }

            if (clock.GetUtcNow() - sentAt < SettleTime)
            {
                return new SendReport(sent, problems, RetryLater: true);
            }

            bool arrived;
            try
            {
                arrived = await sheet.HasMarkerAsync(entry.Marker, ct);
            }
            catch (Exception e) when (e is SheetAccessDeniedException or SheetUnavailableException or SheetNotFoundException)
            {
                return new SendReport(sent, problems, RetryLater: true);
            }

            if (arrived)
            {
                store.Update(entry.Id, _ => null);
                sent.Add(new AddSpendResult(AddSpendStatus.Saved, entry.SheetName, entry.Category ?? SpendCategory.Daily, entry.Amount));
            }
            else
            {
                // Surely not in the spreadsheet: it goes again below, like any waiting entry.
                store.Update(entry.Id, current => current with { State = PendingState.Waiting, Problem = null, SentAt = null });
            }
        }

        // 2. Waiting and blocked entries.
        var retryLater = false;
        foreach (var candidate in store.All().Where(entry => entry.State is PendingState.Waiting or PendingState.Blocked))
        {
            // Taken in one step, so an entry removed in the meantime is not sent. The time is kept before the
            // write starts, so a stop of the app in the middle still leaves an entry that can be settled.
            var before = candidate;
            var entry = store.Update(candidate.Id, current =>
            {
                before = current;
                return current.State is PendingState.Waiting or PendingState.Blocked
                    ? current with { State = PendingState.Sending, SentAt = clock.GetUtcNow() }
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
                    result = await addSpend.AddToSheetAsync(entry.SheetName, category, entry.Amount, entry.Description, entry.Marker, ct);
                }
                catch (Exception)
                {
                    // Something unexpected after the write may have started. The marker settles it later.
                    result = new AddSpendResult(AddSpendStatus.Unknown, entry.SheetName, category);
                }
            }

            switch (result.Status)
            {
                case AddSpendStatus.Saved:
                    store.Update(entry.Id, _ => null);
                    sent.Add(result);
                    break;

                case AddSpendStatus.Unknown:
                    // Stays "sending" with its time. The next send asks the spreadsheet once the time has passed.
                    store.Update(entry.Id, current => current with { Problem = AddSpendStatus.Unknown });
                    retryLater = true;
                    break;

                case AddSpendStatus.Failed or AddSpendStatus.NoAccess:
                    // Nothing was written. The connection or the access is the problem, so the rest would fail too.
                    store.Update(entry.Id, current => current with { State = PendingState.Waiting, Problem = result.Status, SentAt = null });
                    retryLater = true;
                    break;

                default:
                    var after = store.Update(entry.Id, current => current with
                    {
                        State = PendingState.Blocked, Problem = result.Status, SentAt = null,
                    });
                    if (after is not null && (before.State != after.State || before.Problem != after.Problem))
                    {
                        problems.Add(after);
                    }

                    break;
            }

            if (retryLater)
            {
                break;
            }
        }

        // 3. The markers have done their job once no write is in doubt. Leftovers are harmless and go next time.
        if (sent.Count > 0 && !store.All().Any(entry => entry.State == PendingState.Sending))
        {
            try
            {
                await sheet.RemoveMarkersAsync(ct);
            }
            catch (Exception e) when (e is SheetAccessDeniedException or SheetUnavailableException or SheetNotFoundException)
            {
            }
        }

        return new SendReport(sent, problems, retryLater);
    }
}
