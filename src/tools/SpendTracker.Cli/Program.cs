using System.Text;
using SpendTracker.Core;
using SpendTracker.GoogleSheets;

// Runs the flows of the app from the PC:
//   SpendTracker.Cli <key-file> <spreadsheet-id> <amount>        adds an amount to column B
//   SpendTracker.Cli <key-file> <spreadsheet-id> --overview      shows what the landing screen shows
//   SpendTracker.Cli <key-file> <spreadsheet-id> --plan-next     shows what creating the next month sheet would do
//   SpendTracker.Cli <key-file> <spreadsheet-id> --create-next   creates the next month sheet
Console.OutputEncoding = Encoding.UTF8;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: SpendTracker.Cli <key-file> <spreadsheet-id> <amount | --overview | --plan-next | --create-next>");
    return 2;
}

GoogleSpreadsheet spreadsheet;
try
{
    using var keyFile = File.OpenRead(args[0]);
    spreadsheet = new GoogleSpreadsheet(keyFile, args[1]);
}
catch (IOException e)
{
    Console.Error.WriteLine($"Cannot read the key file: {e.Message}");
    return 2;
}

var months = new MonthSheetsService(new GoogleMonthSheets(spreadsheet), TimeProvider.System);

switch (args[2])
{
    case "--overview":
    {
        var overview = await months.GetOverviewAsync(CancellationToken.None);
        Console.WriteLine($"Status: {overview.Status}");
        Console.WriteLine($"Current sheet: {overview.CurrentSheetName} ({MonthMessages.Hint(overview)})");
        Console.WriteLine($"Link: {SheetLink.For("<spreadsheet-id>", overview.CurrentSheetId)}");
        Console.WriteLine($"Newest month sheet: {overview.LatestSheetName ?? "-"}, next: {overview.NextSheetName ?? "-"}");
        return overview.Status == MonthOverviewStatus.Ok ? 0 : 1;
    }

    case "--plan-next":
    {
        var draft = await months.DraftNextAsync(CancellationToken.None);
        if (draft.Problem is not null)
        {
            Console.WriteLine(MonthMessages.For(draft.Problem));
            Console.WriteLine($"Status: {draft.Problem.Status}");
            return 1;
        }

        Console.WriteLine($"Would create \"{draft.NewSheetName}\" as a copy of \"{draft.Source!.Title}\" and empty these cells in it:");
        foreach (var block in draft.BlocksToClear!)
        {
            Console.WriteLine($"  {SheetLayout.Letter(block.FirstColumn)}{block.FirstRow}:{SheetLayout.Letter(block.LastColumn)}{block.LastRow}");
        }

        Console.WriteLine("Nothing was changed.");
        return 0;
    }

    case "--create-next":
    {
        var overview = await months.GetOverviewAsync(CancellationToken.None);
        if (overview.NextSheetName is null)
        {
            Console.WriteLine(overview.Status == MonthOverviewStatus.Ok ? MonthMessages.NoMonthSheets : MonthMessages.Hint(overview));
            return 1;
        }

        var created = await months.CreateNextAsync(overview.NextSheetName, CancellationToken.None);
        Console.WriteLine(MonthMessages.For(created));
        Console.WriteLine($"Status: {created.Status}");
        return created.Status == CreateMonthStatus.Created ? 0 : 1;
    }

    case var option when option.StartsWith("--", StringComparison.Ordinal):
        Console.Error.WriteLine($"Unknown option: {option}");
        return 2;
}

var service = new AddSpendService(new GoogleSpendSheet(spreadsheet), TimeProvider.System);
var result = await service.AddAsync(SpendCategory.Daily, args[2], description: null, CancellationToken.None);

Console.WriteLine(SpendMessages.For(result));
Console.WriteLine($"Status: {result.Status}, sheet: {result.SheetName}, row: {result.Row?.ToString() ?? "-"}");
return result.Status == AddSpendStatus.Saved ? 0 : 1;
