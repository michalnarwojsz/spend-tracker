# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A personal Android app (single user, Samsung Galaxy S25) that writes spending amounts into a Google Sheets spreadsheet. A home-screen widget opens a pop-up where you pick a category (default "Na życie", column B), type an amount and, for paired categories, an optional description. With "+ Split off a part" the user takes parts of one bill out of the typed total into other categories (`BillSplit`; the parts may take all of the total but not more, and what is left stays in the main category). The pop-up stores the spend (all parts together, one month) on the phone and closes at once; a background job then adds it at the bottom of that category's column in the sheet of the month it was typed in. A landing screen (`MainActivity`) shows the current month sheet, lists the regular payments (columns H/J) and can create the next month sheet.

Read these before changing behaviour. They hold decisions the user already approved:
- `docs/superpowers/specs/2026-12-01-spend-widget-design.md`: design, goals, anti-goals
- `docs/superpowers/plans/2026-12-01-spend-widget-mvp.md`: implementation plan (Tasks 1–6)
- `docs/sheet-format.md`: the spreadsheet layout (columns, totals, color codes, new-month rules). It is the reference for any code that reads or writes the sheet.

## Commands

Run these from this folder (the one with `SpendTracker.slnx`). Tooling: .NET 10, xUnit. The user works in JetBrains Rider on Windows.

```
dotnet build                     # whole solution (Android build needs the two private files below)
dotnet test                      # Core unit tests
dotnet test --filter "FullyQualifiedName~AmountParserTests"          # one test class
dotnet test --filter "FullyQualifiedName~AmountParserTests.<Method>" # one test
```

Android (run from `src/SpendTracker.Android`):
```
dotnet build -t:Run -f net10.0-android        # build, install and start on the connected phone/emulator
```
- The csproj finds the SDK and JDK at `%LOCALAPPDATA%\Android\Sdk` and `%LOCALAPPDATA%\Android\jdk`. The emulator is named `SpendTrackerPhone`.
- The build fails on purpose if `Assets/appsettings.json` (`{ "spreadsheetId": "..." }`, see `appsettings.example.json`) or `Assets/service-account.json` (the Google service account key) is missing. Pass `-p:SkipPrivateFilesCheck=true` to skip that check.

Console tool to run the flows from the PC against a real spreadsheet:
```
dotnet run --project tools/SpendTracker.Cli -- <key-file> <spreadsheet-id> <amount | --overview | --plan-next | --create-next>
```
`--plan-next` changes nothing. `--create-next` and `<amount>` write to the spreadsheet. Use the **copy** spreadsheet unless the user says otherwise.

## Architecture

Projects, layered so the rules stay in plain, testable .NET:

- **`SpendTracker.Core`** (`net10.0`, no dependencies): all the rules. It has four services:
  - `AddSpendService` adds to a category's column. `SpendCategory` lists the categories: the spending columns that have a header in row 3, with their header cells. Before writing, the service checks that the header cell still holds the category's header.
  - `MonthSheetsService` gives the landing overview and creates the next month sheet through `NewMonthPlan`.
  - `RegularPaymentsService` handles columns H/J.
  - `SpendQueue` keeps spends typed in the pop-up on the phone (`PendingSpend`, stored by `JsonFileSpendStore`) and sends them through `AddSpendService.AddToSheetAsync`. Every entry keeps the month sheet of the moment it was typed. Each write carries the entry's id as an invisible marker (developer metadata on the row, written in the same atomic batch as the amount), so an entry always ends as saved or not saved, never "not sure". States: `Waiting` → `Sending` (with `SentAt`) → removed when saved; if the answer is lost, the entry stays `Sending` and, once `SpendQueue.SettleTime` (2 min) has passed, the next send asks the spreadsheet for the marker: found means saved, not found means send again. Nothing else is sent while an entry is in doubt, because a late write could land in the row another send would pick. Markers are deleted after a round with no doubt left. `Blocked` (missing sheet, full column, wrong header or formula) is tried again on every send. `Unclear` exists only for entries from the first version, which wrote no marker; the user chooses "Send again" or "Remove".

  Each service talks to the spreadsheet only through a narrow interface (`ISpendSheet`, `IMonthSheets`, `IRegularPaymentsSheet`) and takes a `TimeProvider` for the current date. Status enums plus `*Messages` classes turn results into user-facing text: English text, amounts in Polish style (`12,50 zł`), formatted in code rather than with `pl-PL` culture.
- **`SpendTracker.GoogleSheets`**: implements the Core interfaces with `Google.Apis.Sheets.v4`. Keep the number of calls low, since every call is a round trip on mobile data. A save from the pop-up is 4 calls: one read of the category's columns (values, shown text and backgrounds together), one read of the sheet id plus the number format above, the write, and one read of the new total. Reads do not list the sheets first: Google refuses a range on a missing sheet with 400, and only then does `GoogleSpreadsheet.GetRangeAsync` list the sheets to raise `SheetNotFoundException`. `GoogleSpreadsheet` holds the service-account login and turns Google errors into the three Core exceptions:
  - `SheetNotFoundException`
  - `SheetAccessDeniedException` (401/403/404, refused token)
  - `SheetUnavailableException` (anything else, where the outcome may be unknown)
- **`SpendTracker.Android`** (`net10.0-android`, plain .NET for Android, **not MAUI**, with Android XML layouts): only UI. `SpendWidgetProvider` is the widget, `AddSpendActivity` the pop-up, `MainActivity` the landing screen, which also lists the waiting entries. `PendingSpends` holds the one store of the app, asks WorkManager to send (`SendSpendsWorker`, unique work `send-spends`, needs a connection; a process-wide lock in the worker stops two sends from overlapping, which Android can otherwise cause by stopping a job and starting the next while the first is still running) and posts a notification when an entry becomes `Blocked` (or legacy `Unclear`). `AppConfig` is a lazy singleton that reads the two asset files and wires up the services. Call it off the UI thread.
- **`tools/SpendTracker.Cli`**: the same flows from the command line, for checking against a real sheet.
- **`tests/SpendTracker.Core.Tests`**: xUnit tests of Core with hand-written fakes (`FakeSpendSheet`, `FakeMonthSheets`). There are no tests for the Google or Android layers.

### Safety rules the code enforces (anti-goals from the design)

- Never write to the wrong month, the wrong column, a filled cell, or a row the total does not count. The last counted row is **read from the row-1 formula** (`=SUM(B4:Bn)`, parsed by `TotalRange`), never hard-coded, because sheets differ (97 vs 99). An unexpected formula, a missing month sheet or a full column means: write nothing and tell the user.
- Never report "saved" unless the write succeeded. If the outcome of a write is unknown, the code reads the cell again and reports Saved, Failed or Unknown. The pop-up's message says the spend is kept on the phone, not that it is in the spreadsheet.
- Never add the same spend twice, never leave it unsure: a queued entry whose answer was lost is settled by its marker after `SettleTime`, never re-sent before the spreadsheet says it is not there.
- The month sheet name is a Roman numeral and the year (`XII 2026`, see `MonthSheetName`). It comes from the local date, read once per operation.
- New month sheet: copy the newest month sheet, put it in front, and clear values by the color rules in `docs/sheet-format.md`. The whole thing is one atomic batch request. An unknown background color in H/J aborts it.

## Rules from the user

- Do not reopen these decisions:
  - Plain .NET for Android in C#, not .NET MAUI. IDE: JetBrains Rider.
  - Spreadsheet access through a Google service account whose key file is packed into the app.
  - The project split: rules in a plain C# library with xUnit tests, Google access in its own library, the Android project holds only UI, a console tool runs the flows from the PC.
  - A missing month sheet, a full column, no network, or an unexpected total formula all mean: write nothing and tell the user.
  - Messages in English, amounts in Polish style (`12,50 zł`) formatted in code, not with the device's `pl-PL` culture.
  - If Google refuses the robot account's sign-in, the result is "no access", not "could not reach".
  - If the amount is written but copying the currency look fails, the flow checks the cell again and never says "nothing was saved".
- Facts the user confirmed: the spreadsheet is a native Google Sheets document in the user's personal Google account, and only the user edits it, by hand or through the app, never both at the same moment.
- The design and plan docs stay on disk and are never committed unless the user asks. **Never commit `service-account.json`, `appsettings.json`, or the spreadsheet id.**
- **Never read or write `appsettings.json` or `service-account.json`**, with any tool. This includes shell commands such as `cat`, `type`, `Get-Content`, `cp`, `echo >` or `git add`. `.claude/settings.json` blocks the file tools. It cannot reliably block shell commands, so this rule covers them. Passing the key file's *path* to the console tool or to a build is allowed, because the program reads the file and you do not. If a task needs these files created or changed, tell the user what to do and let them do it.
- Do all testing against the copy spreadsheet. Switch to the real one only when the user says the checks are fine.
- Stop and hand over to the user for steps that need them: Google Cloud console setup, USB debugging on the phone.
- If a command from the plan behaves differently on this PC, report it instead of guessing.

## Open points

- The first amount of a month goes to row 4 and gets no currency look, because there is no amount cell above it to copy the format from. Check how it shows on the copy spreadsheet before deciding on a fix.
