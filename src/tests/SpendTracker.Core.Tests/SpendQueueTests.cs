using SpendTracker.Core;

namespace SpendTracker.Core.Tests;

public sealed class SpendQueueTests : IDisposable
{
    private const string December = "XII 2026";
    private const string January = "I 2027";

    private static readonly DateTimeOffset LastOfDecember = new(2026, 12, 31, 23, 50, 0, TimeSpan.FromHours(1));
    private static readonly DateTimeOffset SecondOfJanuary = new(2027, 1, 2, 9, 0, 0, TimeSpan.FromHours(1));

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "spend-queue-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSpendSheet _sheet = new();
    private readonly JsonFileSpendStore _store;

    public SpendQueueTests()
    {
        _store = new JsonFileSpendStore(Path.Combine(_folder, "pending.json"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private SpendQueue Queue(DateTimeOffset now) => new(_store, new FixedClock(now));

    private Task<SendReport> Send(DateTimeOffset now)
        => Queue(now).SendAsync(_sheet, CancellationToken.None);

    [Fact]
    public void Enqueue_keeps_the_month_it_was_typed_in()
    {
        var result = Queue(LastOfDecember).Enqueue(SpendCategory.Chess, "12,5", "  turniej\n ");

        Assert.Equal(QueueStatus.Queued, result.Status);
        var entry = Assert.Single(_store.All());
        Assert.Equal(December, entry.SheetName);
        Assert.Equal("Szachy", entry.CategoryHeader);
        Assert.Equal(12.5m, entry.Amount);
        Assert.Equal("turniej", entry.Description);
        Assert.Equal(PendingState.Waiting, entry.State);
        Assert.Equal(0, _sheet.ReadCount);
    }

    [Fact]
    public void Invalid_amount_keeps_nothing()
    {
        var result = Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "abc", null);

        Assert.Equal(QueueStatus.InvalidAmount, result.Status);
        Assert.Empty(_store.All());
    }

    [Fact]
    public void Description_is_dropped_for_a_category_without_one()
    {
        Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "5", "bread");

        Assert.Null(Assert.Single(_store.All()).Description);
    }

    [Fact]
    public async Task Sent_later_goes_to_the_month_it_was_typed_in()
    {
        _sheet.AddSheet(December);
        _sheet.AddSheet(January);
        Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "7", null);

        var report = await Send(SecondOfJanuary);

        Assert.False(report.RetryLater);
        Assert.Single(report.Sent);
        Assert.Equal([(December, SheetLayout.Daily, 4, 7m, (string?)null)], _sheet.Writes);
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task Sends_all_in_the_order_they_were_typed()
    {
        _sheet.AddSheet(December);
        var queue = Queue(LastOfDecember);
        queue.Enqueue(SpendCategory.Daily, "1", null);
        queue.Enqueue(SpendCategory.Other, "2", "gift");
        queue.Enqueue(SpendCategory.Daily, "3", null);

        var report = await Send(LastOfDecember);

        Assert.Equal(3, report.Sent.Count);
        Assert.Equal(
            [(December, SheetLayout.Daily, 4, 1m, null), (December, SheetLayout.Other, 4, 2m, "gift"), (December, SheetLayout.Daily, 5, 3m, (string?)null)],
            _sheet.Writes);
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task No_connection_keeps_everything_waiting_and_asks_for_a_retry()
    {
        _sheet.AddSheet(December);
        _sheet.FailReads = true;
        var queue = Queue(LastOfDecember);
        queue.Enqueue(SpendCategory.Daily, "1", null);
        queue.Enqueue(SpendCategory.Daily, "2", null);

        var report = await Send(LastOfDecember);

        Assert.True(report.RetryLater);
        Assert.Empty(report.NewProblems);
        Assert.Equal(1, _sheet.ReadCount);
        Assert.All(_store.All(), entry => Assert.Equal(PendingState.Waiting, entry.State));
        Assert.Equal(AddSpendStatus.Failed, _store.All()[0].Problem);
        Assert.Null(_store.All()[1].Problem);

        _sheet.FailReads = false;
        report = await Send(LastOfDecember);

        Assert.Equal(2, report.Sent.Count);
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task Missing_sheet_blocks_the_entry_and_tells_the_user_once()
    {
        _sheet.AddSheet(December);
        Queue(SecondOfJanuary).Enqueue(SpendCategory.Daily, "4", null);
        Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "5", null);

        var first = await Send(SecondOfJanuary);
        var second = await Send(SecondOfJanuary);

        var problem = Assert.Single(first.NewProblems);
        Assert.Equal(January, problem.SheetName);
        Assert.Equal(PendingState.Blocked, problem.State);
        Assert.Equal(AddSpendStatus.SheetMissing, problem.Problem);
        Assert.Empty(second.NewProblems);
        // The other entry is not held up by it.
        Assert.Equal([(December, SheetLayout.Daily, 4, 5m, (string?)null)], _sheet.Writes);
        Assert.False(first.RetryLater);

        // The user creates the sheet; the next round sends it.
        _sheet.AddSheet(January);
        var third = await Send(SecondOfJanuary);

        Assert.Single(third.Sent);
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task Lost_answer_after_the_write_arrived_ends_as_saved_without_a_second_write()
    {
        _sheet.AddSheet(December);
        _sheet.FailWriteAfterStoring = true;
        Queue(LastOfDecember).Enqueue(SpendCategory.School, "6", "zeszyty");

        var first = await Send(LastOfDecember);

        Assert.True(first.RetryLater);
        Assert.Empty(first.NewProblems);
        Assert.Equal(PendingState.Sending, Assert.Single(_store.All()).State);

        // Too early to ask: nothing happens and nothing else is sent.
        _sheet.FailWriteAfterStoring = false;
        var early = await Send(LastOfDecember.AddMinutes(1));
        Assert.True(early.RetryLater);
        Assert.Equal(1, _sheet.WriteAttempts);

        var later = await Send(LastOfDecember.AddMinutes(3));

        Assert.False(later.RetryLater);
        Assert.Single(later.Sent);
        Assert.Empty(later.NewProblems);
        Assert.Equal(1, _sheet.WriteAttempts);
        Assert.Single(_sheet.Writes);
        Assert.Empty(_store.All());
        Assert.Empty(_sheet.Markers);
    }

    [Fact]
    public async Task Lost_answer_when_the_write_did_not_arrive_sends_it_again()
    {
        _sheet.AddSheet(December);
        _sheet.FailWriteBeforeStoring = true;
        Queue(LastOfDecember).Enqueue(SpendCategory.School, "6", "zeszyty");

        await Send(LastOfDecember);
        _sheet.FailWriteBeforeStoring = false;
        var later = await Send(LastOfDecember.AddMinutes(3));

        Assert.Single(later.Sent);
        Assert.Empty(later.NewProblems);
        Assert.Equal([(December, SheetLayout.School, 4, 6m, "zeszyty")], _sheet.Writes);
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task Waiting_entries_are_held_until_the_doubtful_one_is_settled()
    {
        _sheet.AddSheet(December);
        var queue = Queue(LastOfDecember);
        queue.Enqueue(SpendCategory.Daily, "1", null);
        _sheet.FailWriteAfterStoring = true;
        await Send(LastOfDecember);
        _sheet.FailWriteAfterStoring = false;
        queue.Enqueue(SpendCategory.Daily, "2", null);

        await Send(LastOfDecember.AddSeconds(30));
        Assert.Single(_sheet.Writes);

        var later = await Send(LastOfDecember.AddMinutes(3));

        Assert.Equal(2, later.Sent.Count);
        Assert.Equal([(December, SheetLayout.Daily, 4, 1m, null), (December, SheetLayout.Daily, 5, 2m, (string?)null)], _sheet.Writes);
    }

    [Fact]
    public async Task No_connection_for_the_check_keeps_the_entry_in_doubt_without_telling_the_user()
    {
        _sheet.AddSheet(December);
        _sheet.FailWriteAfterStoring = true;
        Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "1", null);
        await Send(LastOfDecember);
        _sheet.FailWriteAfterStoring = false;
        _sheet.FailReads = true;

        var report = await Send(LastOfDecember.AddMinutes(3));

        Assert.True(report.RetryLater);
        Assert.Empty(report.NewProblems);
        Assert.Equal(PendingState.Sending, Assert.Single(_store.All()).State);
    }

    [Fact]
    public async Task App_stopped_in_the_middle_of_a_write_is_settled_by_the_marker()
    {
        _sheet.AddSheet(December);
        var id = Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "6", null).Entry!.Id;
        _store.Update(id, entry => entry with { State = PendingState.Sending, SentAt = LastOfDecember });

        var report = await Send(LastOfDecember.AddMinutes(5));

        Assert.Empty(report.NewProblems);
        Assert.Single(report.Sent);
        Assert.Equal([(December, SheetLayout.Daily, 4, 6m, (string?)null)], _sheet.Writes);
    }

    [Fact]
    public async Task Entry_from_the_first_version_left_as_sending_is_for_the_user()
    {
        _sheet.AddSheet(December);
        var id = Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "6", null).Entry!.Id;
        _store.Update(id, entry => entry with { State = PendingState.Sending, SentAt = null });

        var report = await Send(LastOfDecember);

        Assert.Equal(PendingState.Unclear, Assert.Single(report.NewProblems).State);
        Assert.Empty(_sheet.Writes);
    }

    [Fact]
    public async Task Unclear_entry_goes_again_when_the_user_says_so()
    {
        _sheet.AddSheet(December);
        var queue = Queue(LastOfDecember);
        var id = queue.Enqueue(SpendCategory.Daily, "6", null).Entry!.Id;
        _store.Update(id, entry => entry with { State = PendingState.Unclear, Problem = AddSpendStatus.Unknown });

        queue.SendAgain(id);
        var report = await Send(LastOfDecember);

        Assert.Single(report.Sent);
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task Markers_are_removed_after_a_round_with_no_doubt_left()
    {
        _sheet.AddSheet(December);
        Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "1", null);

        await Send(LastOfDecember);

        Assert.Equal(1, _sheet.MarkerRemovals);
        Assert.Empty(_sheet.Markers);
    }

    [Fact]
    public void Remove_leaves_an_entry_that_is_being_sent()
    {
        var queue = Queue(LastOfDecember);
        var sending = queue.Enqueue(SpendCategory.Daily, "1", null).Entry!.Id;
        var waiting = queue.Enqueue(SpendCategory.Daily, "2", null).Entry!.Id;
        _store.Update(sending, entry => entry with { State = PendingState.Sending });

        Assert.False(queue.Remove(sending));
        Assert.True(queue.Remove(waiting));
        Assert.Equal(sending, Assert.Single(_store.All()).Id);
    }

    [Fact]
    public async Task Split_bill_keeps_the_rest_in_its_category_and_each_part_in_its_own()
    {
        _sheet.AddSheet(December);

        var result = Queue(LastOfDecember).Enqueue(
            SpendCategory.Daily, "150", null, [new SplitPart(SpendCategory.Other, "50", "Clothes")]);

        Assert.Equal(QueueStatus.Queued, result.Status);
        Assert.Equal(
            [("Na życie (jedzenie+chemia)", 100m, (string?)null), ("Ekstra (jednorazowe)", 50m, "Clothes")],
            _store.All().Select(entry => (entry.CategoryHeader, entry.Amount, entry.Description)));
        Assert.All(_store.All(), entry => Assert.Equal(December, entry.SheetName));
        Assert.Equal(
            "Saved 100,00 zł for Na życie (jedzenie+chemia), 50,00 zł for Ekstra (jednorazowe). They go to the spreadsheet in the background.",
            QueueMessages.For(result));

        await Send(LastOfDecember);

        Assert.Equal(
            [(December, SheetLayout.Daily, 4, 100m, null), (December, SheetLayout.Other, 4, 50m, (string?)"Clothes")],
            _sheet.Writes);
    }

    [Fact]
    public void Split_with_several_parts_takes_them_all_out()
    {
        var result = Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "150,50", null,
        [
            new SplitPart(SpendCategory.Other, "50", "Clothes"),
            new SplitPart(SpendCategory.School, "20,25", "Zeszyty"),
            new SplitPart(SpendCategory.Fuel, "10", "ignored"),
        ]);

        Assert.Equal([70.25m, 50m, 20.25m, 10m], result.Entries.Select(entry => entry.Amount));
        Assert.Null(result.Entries[3].Description);
    }

    [Fact]
    public void Parts_may_take_all_of_the_bill_and_then_nothing_stays_in_its_category()
    {
        var result = Queue(LastOfDecember).Enqueue(
            SpendCategory.Daily, "50", null, [new SplitPart(SpendCategory.Other, "50", "Clothes")]);

        var entry = Assert.Single(result.Entries);
        Assert.Equal("Ekstra (jednorazowe)", entry.CategoryHeader);
        Assert.Single(_store.All());
    }

    [Fact]
    public void Parts_above_the_bill_keep_nothing()
    {
        var result = Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "50", null,
            [new SplitPart(SpendCategory.Other, "30", null), new SplitPart(SpendCategory.Fuel, "30", null)]);

        Assert.Equal(QueueStatus.PartsExceedTotal, result.Status);
        Assert.Empty(_store.All());
        Assert.Equal("The split parts are 10,00 zł more than the bill. Nothing was saved.", QueueMessages.For(result));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("1,234")]
    public void Invalid_part_keeps_nothing_and_names_the_part(string part)
    {
        var result = Queue(LastOfDecember).Enqueue(SpendCategory.Daily, "50", null,
            [new SplitPart(SpendCategory.Other, "5", null), new SplitPart(SpendCategory.Fuel, part, null)]);

        Assert.Equal(QueueStatus.InvalidPartAmount, result.Status);
        Assert.Equal(1, result.PartIndex);
        Assert.Empty(_store.All());
    }

    [Fact]
    public void Remainder_line_follows_the_typing()
    {
        Assert.Equal("Stays in Na życie (jedzenie+chemia): 100,00 zł of 150,00 zł",
            QueueMessages.Remainder(BillSplit.Check("150", ["50"]), SpendCategory.Daily));
        Assert.Equal("Nothing stays in Paliwo: the parts take all 50,00 zł.",
            QueueMessages.Remainder(BillSplit.Check("50", ["20", "30"]), SpendCategory.Fuel));
        Assert.Equal("The parts are 5,00 zł more than the bill of 50,00 zł.",
            QueueMessages.Remainder(BillSplit.Check("50", ["55"]), SpendCategory.Fuel));
        Assert.Null(QueueMessages.Remainder(BillSplit.Check("", ["5"]), SpendCategory.Fuel));
    }

    [Fact]
    public void Store_survives_a_new_instance()
    {
        Queue(LastOfDecember).Enqueue(SpendCategory.School, "1234567,89", "książki");

        var reopened = new JsonFileSpendStore(Path.Combine(_folder, "pending.json")).All();

        var entry = Assert.Single(reopened);
        Assert.Equal(1234567.89m, entry.Amount);
        Assert.Equal("książki", entry.Description);
        Assert.Equal("Szkoła", entry.CategoryHeader);
        Assert.Equal(LastOfDecember, entry.CreatedAt);
    }

    [Fact]
    public void Unreadable_file_is_kept_aside_and_the_store_starts_empty()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "pending.json");
        File.WriteAllText(path, "{ not json");

        var store = new JsonFileSpendStore(path);

        Assert.Empty(store.All());
        Assert.Single(Directory.GetFiles(_folder, "pending.json.broken-*"));
    }

    [Fact]
    public void Messages_name_amount_category_and_reason()
    {
        var entry = new PendingSpend(Guid.NewGuid(), January, "Paliwo", 250m, null, SecondOfJanuary,
            PendingState.Blocked, AddSpendStatus.SheetMissing);

        Assert.Equal("250,00 zł · Paliwo", QueueMessages.Line(entry));
        Assert.Equal("I 2027 · Sheet \"I 2027\" does not exist yet", QueueMessages.State(entry));
        Assert.Equal(
            "Saved 250,00 zł for Paliwo. It goes to the spreadsheet in the background. 1 earlier spend needs you: open the app.",
            QueueMessages.For(new QueueResult(QueueStatus.Queued, [entry]), needAttention: 1));
    }
}
