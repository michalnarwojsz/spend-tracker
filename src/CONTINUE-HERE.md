# Spend Tracker: continue from here

Paste this whole file as the first message of a new session.

---

We are continuing work on my personal Android app "Spend Tracker". Please read the two documents below fully before you answer, then read "State of the work" and pick up exactly at "Where we stopped".

## Documents to read first

1. Design (approved by me): `E:\scripts\SpendTracker\docs\superpowers\specs\2026-12-01-spend-widget-design.md`
2. Implementation plan (approved by me, without the git steps): `E:\scripts\SpendTracker\docs\superpowers\plans\2026-12-01-spend-widget-mvp.md`
3. Spreadsheet format (all columns, totals, income, color coding): `E:\scripts\SpendTracker\docs\sheet-format.md`

## What the app is

1. A home screen button on my Android phone opens a small pop-up with a number box.
2. The typed amount is added at the bottom of column B ("Na życie (jedzenie+chemia)") of the current month's sheet in my Google spreadsheet.
3. Month sheets are named with a Roman numeral month and the year, for example `XII 2026`. Amounts start in row 4. Cell B1 is `=SUM(B4:B97)`.
4. An exported copy of the spreadsheet, used to learn the format, is at `C:\Users\michal.narwojsz\Downloads\wydatki i długi (1).ods`.

## Decisions already made (do not reopen)

1. App type: plain .NET for Android in C#, not .NET MAUI. IDE: JetBrains Rider.
2. Spreadsheet access: a Google service account ("robot account") whose key file is packed into the app.
3. Project folder: `E:\scripts\SpendTracker`, with its own git repository (not created yet).
4. Rules live in a plain C# library with xUnit tests. Google access lives in its own plain library. The Android project holds only the widget and the pop-up. A small console tool runs the flow from the PC.
5. A missing month sheet, a full column, no network, or an unexpected B1 formula all mean: write nothing and tell me.
6. All work uses a copy of my spreadsheet until the final step.
7. Messages in English, amounts shown in Polish style (`12,50 zł`).

## Facts I confirmed

1. The live document is a native Google Sheets document.
2. It is in my personal Google account.
3. Only I edit it, by hand or through the app, never both at the same moment.
4. My phone is a Samsung Galaxy S25.

## State of the work (updated on 2026-12-04, end of day)

1. I approved the plan with one change: no git for now. Skip every git step (repository, ignore file, commits).
2. I chose: you do all six tasks yourself in one session, with one independent review at the end.
3. Done and checked on the PC: the solution `SpendTracker.slnx`, `SpendTracker.Core` with 63 passing tests (plan Tasks 2 and 3), `SpendTracker.GoogleSheets` and the console tool `tools/SpendTracker.Cli` (plan Task 4, steps 2 and 3). The Google part builds but has not been run against a real spreadsheet yet.
4. The .NET Android workload is installed (checked: `dotnet workload list` shows `android`, version 36.1.118). The Android SDK and a Java JDK are not installed yet (plan Task 1 step 3).
5. Google setup so far, done by me in my private Google account: the Google Cloud project "SpendTracker" exists and "Google Sheets API" is enabled for it. I also made a copy of the spending spreadsheet in Google Drive.
6. Not done: the rest of the Google setup (see below), the check against the copy spreadsheet (Task 4 step 4), and the Android project (plan Task 1 steps 2 to 4 for Android, and Tasks 5 and 6). The folder `src\SpendTracker.Android\Assets` exists and is empty, ready for the key file.

## Landing screen (added on 2026-12-04, not in the design or the plan)

1. The app now opens on a landing screen (`MainActivity`). It shows the name of the current month's sheet, opens that sheet in Google Sheets when touched, and has a button that creates the next month's sheet. The widget still opens the pop-up.
2. The rules for a new month sheet are in `docs\sheet-format.md`, section "New Month Sheet".
3. Checked on the PC: the whole solution builds and the unit tests pass. Not checked yet: the look of the screen on the phone, opening Google Sheets on the right sheet, and creating a sheet in a real spreadsheet.
4. The console tool has three new options for this: `--overview`, `--plan-next` (changes nothing) and `--create-next`.
5. Swiping down on the landing screen reads the spreadsheet again. This uses the package `Xamarin.AndroidX.SwipeRefreshLayout`.
6. Between the card and the create button there is a "Regular payments" section for the current month. It lists the colored amount cells of columns H and J. The ones with no amount yet are shown with a number box in the color of the cell; a typed amount is saved into that cell. The ones with an amount are in a group that is closed at first. Zero is accepted as an amount here, because the sheet holds `0,00 zł` for months with nothing to pay.
7. An Android emulator is installed on the PC (virtual phone `SpendTrackerPhone`). The landing screen and the payments list were checked in it against the real spreadsheet. Saving a payment was not tried against a real spreadsheet yet.

## Choices made while building that differ from the plan

1. Amounts in messages use a Polish number style written out in code, not the device's `pl-PL` settings. The text is the same.
2. If Google refuses the robot account's sign-in, the result is "no access", not "could not reach".
3. If the amount is written but copying the currency look fails, the flow checks the cell again and never says "nothing was saved".
4. Open point: the first amount of a month goes to B4 and gets no currency look, because there is no amount cell above it to copy from. Check how it shows on the copy spreadsheet before deciding on a fix.

## Where we stopped

Start the new session by asking me how far I got with the Google steps below. Do not ask the old two questions again.

Google steps still to do by me (plan Task 4 step 1):

1. In the "SpendTracker" project: "IAM & Admin" → "Service Accounts" → create a service account, then under its "Keys" add a new JSON key. A `.json` file downloads.
2. Share the **copy** spreadsheet with the service account's email address as Editor.
3. Save the key as `E:\scripts\SpendTracker\src\SpendTracker.Android\Assets\service-account.json`.
4. Give you the id of the copy (the part of its web address between `/d/` and `/edit`).

What you do next, in this order:

1. Without waiting for the Google steps: create the Android project with `dotnet new android` in `src/SpendTracker.Android`, add it to the solution with its references, install the Android SDK and JDK (plan Task 1 steps 3 and 4), and check that the whole solution builds.
2. When the Google steps are done: run plan Task 4 step 4 with the console tool against the copy.
3. Then plan Task 5 (the pop-up) and Task 6 (the widget). USB debugging on the phone is needed at Task 5 step 3.
4. At the end: one independent review of all the code.

## Rules to keep

1. Design and plan files stay on disk and are never committed to git unless I ask.
2. The Google key file and the spreadsheet id are never committed.
3. Two steps still need me: the rest of the Google Cloud setup in the browser, and turning on USB debugging on the phone. Stop and tell me when you reach each of them.
4. The Android commands in the plan have not been tried on my PC yet. If one behaves differently, say so instead of guessing.
