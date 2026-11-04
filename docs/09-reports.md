# 09 — Reports

Reports are on the website under **Reports** in the left-hand menu (R-34). Each report has its own permission,
so each one is shown only to people allowed to see it. Every report can be viewed on screen, downloaded as a
PDF, and its detail downloaded as CSV for Excel.

## Cash / non-cash ✅ (R-33, Q-83)

A daily check, **one report per lender**, that every change to every loan's principal, interest and late fees
is explained by a transaction. It works like HELMS's cash/non-cash process.

> **An advice should never happen.** Every change to a balance is supposed to write a transaction. An advice
> means something went wrong: a change that wasn't saved completely, a bug in the code, or someone changing
> data or code outside the normal, tested path. Staff review the loan to find out why.

### What it needs

The report doesn't add up the existing payment and interest rows. Those rows are recalculated when a payment is
backdated or reversed (see 02, "Posting, backdating and reversing"), so last week's numbers can change today.
Instead it relies on two new records that are only ever added to, never changed:

1. **The transaction journal** (`LoanTransaction`, see 02). Every change to principal, interest or late fees
   adds journal rows at the moment it happens. A backdated payment adds its own `PAYMENT` row **plus**
   `RECALC` rows for the difference it made to the interest days and payment splits it recalculated. Those
   come from comparing each recalculated row before and after, not from the loan's balances, so the check
   below stays independent.
2. **The daily balance snapshot** (`LoanBalanceSnapshot`, see 02). At the end of each business day, each
   loan's principal, interest (to 6 decimals) and late fee balance.

### The business day

The business day ends at the cutoff time in the `BusinessDayCutoff` setting (see 02, "SystemSetting"),
in the business time zone (Q-65). Each day starts at the previous day's cutoff, so only one time needs to be
set. Activity posted after the cutoff belongs to the next business day.

The snapshot records the **last journal row it includes**. The report then compares exactly the rows between
two snapshots, so a payment posted a second before or after the cutoff can never fall into a gap or be counted
twice.

### The end-of-day job

Runs every day just after the cutoff (job `Sls.Jobs.EndOfDay`). Interest charged by the nightly interest job
counts for the business day in which that job ran.

1. Takes the snapshot of every loan, together with the last journal row number, as one consistent picture of
   the database (SQL Server snapshot isolation), so a payment posted while it runs is either wholly in it or
   wholly in the next day.
2. For every loan and each of the three balances (principal, interest, late fees):
   `yesterday's snapshot + the day's journal rows = today's snapshot`. A loan loaded during the day starts
   from 0, and its `LOAD` row explains its opening balance.
3. Saves one **advice** for each balance that doesn't add up:

| Advice | Meaning |
|--------|---------|
| `NO_TRANSACTION` | The balance changed and no transaction explains it |
| `NO_BALANCE_CHANGE` | There are transactions but the balance didn't change |
| `AMOUNT_DIFFERS` | There are transactions and the balance changed, but by a different amount |

Transactions that net to zero on their own (for example a payment and its reversal on the same day) are fine.
Amounts are compared exactly: to the cent for principal and fees, to 6 decimals for interest.

4. Records the run (`CashNonCashRun`) with its counts. The run, snapshots and advices are saved together or
   not at all. If the job fails or doesn't run, the report for that day says so instead of showing an empty,
   clean report. If it missed days, the next run compares with the last one that ran and covers all of them.

**The first run is a baseline.** Loans loaded before the journal existed have no transactions to explain their
balances, so the very first run only records the snapshot. Checking starts with the second run.

### Looking back ✅

A backdated payment or reversal changes interest and payment splits on **past** days. It appears on the
report for the day it was **posted**, as `RECALC` transactions with their effective dates shown. A past day's
report never changes. Any past business day's report can be viewed again.

### The report (per lender, per business day)

1. **Summary:** opening balances, then the day's activity by transaction type, then closing balances, for
   principal, interest and late fees. Opening + activity = closing for the lender as a whole.
   - **Cash:** payments and reversals, split by source (ACH, check, other), so they can be matched to the
     bank deposit and the ACH file.
   - **Non-cash:** loans loaded, interest accrued, recalculations, late fees charged and waived, and later,
     adjustments.
2. **Advices:** each one with the loan number, borrower account number, which balance, the balance change,
   the transaction total and the difference. Each links to the loan.
3. Downloads: **PDF** of the whole report; **CSV** of the advices and of the day's transactions.

### Reviewing advices ✅ (approved 2026-11-04)

Each advice stays **open** until a staff member with update access to the report
records what caused it and marks it **reviewed**. Their name, the time and the note are kept. Advices are
never deleted. While any advice is open, a warning shows on the Home page for everyone who can see the report.

### Permissions

On the Users page grid, the report's page is **Cash / Non-Cash Report**, with the rows of *Cash Non Cash
Advice* and *Loan Transaction*:

| Grant | Allows |
|-------|--------|
| I on any of its fields | Viewing the report and downloading it (it appears under Reports in the menu) |
| U on *Cash Non Cash Advice › Status* and *› Review Note* | Also marking advices reviewed. Who and when are recorded by the system |

The report shows every lender. Restricting someone to certain lenders isn't part of the permission system
yet.

## Other reports this makes possible (not yet specified)

All are queries over the journal and snapshots, so they come cheaply once cash/non-cash exists:

- Daily payment register: cash posted by date, source and lender
- Reversals and ACH returns register, with return codes
- Interest accrual summary: by lender and program, daily and month to date
- Portfolio trial balance as of any business day, by lender
- Delinquency aging: 30 / 60 / 90 / 120+ days
- Loan load summary, from the batch log
