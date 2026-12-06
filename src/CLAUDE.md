# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A personal Android app (single user, Samsung Galaxy S25) that writes spending amounts into a Google Sheets spreadsheet. A home-screen widget opens a pop-up where you pick a category (default "Na życie", column B), type an amount and, for paired categories, an optional description. The amount goes at the bottom of that category's column in the current month's sheet. A landing screen (`MainActivity`) shows the current month sheet, lists the regular payments (columns H/J) and can create the next month sheet.

Read these before changing behaviour. They hold decisions the user already approved:
- `docs/superpowers/specs/2026-12-01-spend-widget-design.md`: design, goals, anti-goals
- `docs/superpowers/plans/2026-12-01-spend-widget-mvp.md`: implementation plan (Tasks 1–6)
- `docs/sheet-format.md`: the spreadsheet layout (columns, totals, color codes, new-month rules). It is the reference for any code that reads or writes the sheet.
- `CONTINUE-HERE.md`: the current state of the work, decisions you must not reopen, and where the last session stopped.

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

- **`SpendTracker.Core`** (`net10.0`, no dependencies): all the rules. It has three services:
  - `AddSpendService` adds to a category's column. `SpendCategory` lists the categories: the spending columns that have a header in row 3, with their header cells. Before writing, the service checks that the header cell still holds the category's header.
  - `MonthSheetsService` gives the landing overview and creates the next month sheet through `NewMonthPlan`.
  - `RegularPaymentsService` handles columns H/J.

  Each service talks to the spreadsheet only through a narrow interface (`ISpendSheet`, `IMonthSheets`, `IRegularPaymentsSheet`) and takes a `TimeProvider` for the current date. Status enums plus `*Messages` classes turn results into user-facing text: English text, amounts in Polish style (`12,50 zł`), formatted in code rather than with `pl-PL` culture.
- **`SpendTracker.GoogleSheets`**: implements the Core interfaces with `Google.Apis.Sheets.v4`. `GoogleSpreadsheet` holds the service-account login and turns Google errors into the three Core exceptions:
  - `SheetNotFoundException`
  - `SheetAccessDeniedException` (401/403/404, refused token)
  - `SheetUnavailableException` (anything else, where the outcome may be unknown)
- **`SpendTracker.Android`** (`net10.0-android`, plain .NET for Android, **not MAUI**, with Android XML layouts): only UI. `SpendWidgetProvider` is the widget, `AddSpendActivity` the pop-up, `MainActivity` the landing screen. `AppConfig` is a lazy singleton that reads the two asset files and wires up the services. Call it off the UI thread.
- **`tools/SpendTracker.Cli`**: the same flows from the command line, for checking against a real sheet.
- **`tests/SpendTracker.Core.Tests`**: xUnit tests of Core with hand-written fakes (`FakeSpendSheet`, `FakeMonthSheets`). There are no tests for the Google or Android layers.

### Safety rules the code enforces (anti-goals from the design)

- Never write to the wrong month, the wrong column, a filled cell, or a row the total does not count. The last counted row is **read from the row-1 formula** (`=SUM(B4:Bn)`, parsed by `TotalRange`), never hard-coded, because sheets differ (97 vs 99). An unexpected formula, a missing month sheet or a full column means: write nothing and tell the user.
- Never report "saved" unless the write succeeded. If the outcome of a write is unknown, the code reads the cell again and reports Saved, Failed or Unknown.
- The month sheet name is a Roman numeral and the year (`XII 2026`, see `MonthSheetName`). It comes from the local date, read once per operation.
- New month sheet: copy the newest month sheet, put it in front, and clear values by the color rules in `docs/sheet-format.md`. The whole thing is one atomic batch request. An unknown background color in H/J aborts it.

## Rules from the user

- Do not reopen the decisions listed in `CONTINUE-HERE.md`. These include plain .NET Android, the service-account key packed into the APK, and the project split.
- The design and plan docs stay on disk and are never committed unless the user asks. **Never commit `service-account.json`, `appsettings.json`, or the spreadsheet id.**
- **Never read or write `appsettings.json` or `service-account.json`**, with any tool. This includes shell commands such as `cat`, `type`, `Get-Content`, `cp`, `echo >` or `git add`. `.claude/settings.json` blocks the file tools. It cannot reliably block shell commands, so this rule covers them. Passing the key file's *path* to the console tool or to a build is allowed, because the program reads the file and you do not. If a task needs these files created or changed, tell the user what to do and let them do it.
- Do all testing against the copy spreadsheet. Switch to the real one only when the user says the checks are fine.
- Stop and hand over to the user for steps that need them: Google Cloud console setup, USB debugging on the phone.
- If a command from the plan behaves differently on this PC, report it instead of guessing.
