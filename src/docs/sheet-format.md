# Spending Spreadsheet Format {#root}

Date: 2026-12-04

Sources:

1. The meaning of the columns and of the colors was described by the user on 2026-12-04.
2. Cell positions, formulas and color values were read from the exported file `wydatki i długi (1).ods` (exported on 2026-12-01), sheets `XII 2026`, `XI 2026`, `X 2026`, `IX 2026` and `VI 2026`, and confirmed by the user.

## Purpose {#purpose}

This document describes how one month sheet of the family spending spreadsheet is laid out: which column holds what, where the totals are, and what the cell colors mean. It is the reference for any app feature that reads or writes the spreadsheet.

## Month Sheets {#sheets}

1. There is one sheet per month.
2. The sheet name is the month as a Roman numeral, one space, and the four digit year. Examples: `XI 2026`, `XII 2026`.
3. The user creates each month sheet by hand, because it carries over the regular payments.

## Rows {#rows}

1. Row 1 holds the totals.
2. Row 2 is empty.
3. Row 3 holds the headers.
4. Data starts in row 4 in every column and goes down.

## Columns {#columns}

There are two kinds of spending columns.

1. Amount only: each cell holds one amount, with no description.
2. Paired: two columns side by side. The left column holds a free-text description, the right column holds the amount.

| Column | Kind | Content |
|---|---|---|
| B | Amount only | Daily spendings, such as food. The default category in the app's pop-up. |
| E | Amount only | Car fuel spendings, in the same format as column B. |
| G | Description | Free-text description of each school spending in column H. |
| H | Amount | School-related spendings. |
| I | Description | Free-text description of each regular monthly spending in column J. |
| J | Amount | Regular monthly spendings, such as the mortgage loan and transport tickets. |
| K | Description | Description of each chess-related spending in column L. |
| L | Amount | Chess-related spendings, such as tournament fees. |
| M | Description | Description of each spending in column N. |
| N | Amount | All other spendings that do not fit any category above. |
| S | Label | Label of each income in column T. |
| T | Amount | Income amounts. |

Amounts are numbers shown as Polish currency, for example `13.85 zł`. An amount cell can also hold a formula that adds several numbers, for example `=124+40`.

### Headers And Totals {#columns.headers}

| Column(s) | Header cell | Header text | Total cell | Total formula |
|---|---|---|---|---|
| B | B3 | `Na życie (jedzenie+chemia)` | B1 | `=SUM(B4:B97)` |
| E | E3 | `Paliwo` | E1 | `=SUM(E4:E97)` |
| G;H | H3 | `Szkoła` | H1 | `=SUM(H4:H97)` |
| I;J | none | none | J1 | `=SUM(J4:J97)` |
| K;L | K3 | `Szachy` | L1 | `=SUM(L4:L97)` |
| M;N | M3 | `Ekstra (jednorazowe)` | N1 | `=SUM(N4:N97)` |
| S;T | S3 | `wpływy` | T1 | `=SUM(T4:T17)` |

1. The pair I;J has no header.
2. For paired columns the header is not always above the same half of the pair. It is above the amount column for G;H and above the description or label column for K;L, M;N and S;T.
3. The last row of the spending sums is not the same in every sheet. It is 97 in most sheets and 99 in `VI 2026`. Code must read it from the formula and not fix it.
4. The income sum counts only rows 4 to 17.

### Other Columns {#columns.other}

1. Columns A, C, D, F, O, P and R are empty and act as spacing.
2. Stray values exist in these columns and must be ignored: a single `` ` `` character in O37 or O39 of each checked sheet, and the number `30.06` in A87 of one older sheet.
3. Cell U1 holds the label `Bilans`.
4. Cell V1 holds the balance, `=T1-Q1`, which is income minus spendings.

### How The App Adds A Spend {#columns.app}

These points are calls by the author of the code, not rules given by the user.

1. The pop-up offers the spending columns that have a header: B, E, G;H, K;L and M;N, named by their headers. I;J (no header) and S;T (income) are not offered.
2. Before writing, the app checks that the header cell still holds the expected text. If it does not, nothing is written.
3. The pop-up adds single payments only, never regular payments. The new row is at the bottom of the column: below the last row whose amount is filled, whose description is filled, or whose amount cell has a regular payment color (`#fff2cc` or `#fce5cd`), even when that cell is empty.
4. The description, if given, and the amount are written in one request together with their look: no background, no italic, and the number format of the amount cell above. So a new payment always looks like a single payment.

## Total Sum {#total}

Cell Q1 holds the total sum of all spendings. Its formula is `=SUM(B1:P1)`, the sum of the column totals in row 1.

## Income {#income}

Income is kept in the pair S and T. Each income has its label in column S and its amount in column T. Cell T1 holds the income total.

## Color Coding {#colors}

Columns H and J hold regular payments that are due every month. Every regular payment has a colored background on its amount cell. The shade and the text style tell how the payment is made.

| Payment | Background | Amount text |
|---|---|---|
| Automatic, scheduled in the bank | `#fff2cc` (light orange, close to yellow) | Italic |
| Manual, must be sent by hand every month | `#fce5cd` (darker orange) | Not italic |
| Not regular, added during the month (column H) | No color | Not italic |

1. Only the amount cells in H and J are colored. The description cells in G and I have no background.
2. The rules are the same in column H and in column J.
3. Column H can hold both regular payments and extra payments that are not regular. The extra ones have no colored background.
4. Cell H12 has an explicit white background, `#ffffff`. It looks the same as no color and must be treated as no color.

## New Month Sheet {#new-month}

Rules given by the user on 2026-12-04 for making the sheet of the next month. The app follows them when the user presses the create button on the landing screen.

1. The new sheet is a copy of the newest month sheet in the spreadsheet.
2. The new sheet gets the name of the month after that sheet. A copy of `XII 2026` is named `I 2027`.
3. The new sheet is placed in front of the sheet it was copied from, so the newest month stays first.
4. Only values are removed from the copy. The look of every cell stays, and so do the formulas in row 1.

### What Is Removed {#new-month.removed}

| Columns | What is removed from the copy |
|---|---|
| B | All amounts. |
| E | All amounts. |
| G;H and I;J, automatic regular payment | Nothing. Description and amount stay. |
| G;H and I;J, manual regular payment | The amount only. The description stays. |
| G;H and I;J, row with no color | The amount and the description. |
| K;L | All amounts and descriptions. |
| M;N | All amounts and descriptions. |
| S;T | All amounts. The labels in column S stay. |

### How The App Applies The Rules {#new-month.app}

These points are calls by the author of the code, not rules given by the user.

1. The kind of a payment is read from the background color of its amount cell only. Italic text is not checked.
2. In each column, rows are emptied from row 4 to the last row counted by that column's total in row 1. Cells below that row are left alone.
3. If a total in row 1 is not a SUM of its own column from row 4, nothing is created and the user is told which cell is wrong.
4. If an amount cell in H or J has a background other than `#fff2cc`, `#fce5cd`, white or none, nothing is created and the user is told which cell it is.
5. The copy and the removal are sent to Google as one request, so the spreadsheet never holds a half-cleaned sheet.
