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
   loan's principal, interest and late fee balance.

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
Amounts are compared exactly, to the cent.

4. Records the run (`CashNonCashRun`) with its counts. The run, snapshots and advices are saved together or
   not at all. If the job fails or doesn't run, the report for that day says so instead of showing an empty,
   clean report. If it missed days, the next run compares with the last one that ran and covers all of them.

**The first run is a baseline.** Loans loaded before the journal existed have no transactions to explain their
balances, so the very first run only records the snapshot. Checking starts with the second run.

### Looking back ✅

A backdated payment or reversal changes interest and payment splits on **past** days. It appears on the
report for the day it was **posted**, as `RECALC` transactions with their effective dates shown. A past day's
report never changes. Any past business day's report can be viewed again.

**Exception (2026-11-09, Q-29):** when interest changed to whole cents, the stored interest on every past
snapshot and journal row was rounded one by one, so reports for days checked before then can be a few cents
apart without an advice. The report says so on those days. This only affects development data.

### The report (per lender, per business day)

1. **Summary:** opening balances, then the day's activity by transaction type, then closing balances, for
   principal, interest and late fees. Opening + activity = closing for the lender as a whole.
   - **Cash:** payments and reversals, split by source (ACH, check, other), so they can be matched to the
     bank deposit and the ACH file.
   - **Non-cash:** loans loaded, interest accrued, recalculations, late fees charged and waived, and later,
     adjustments.
2. **Advices:** each one with the loan number, borrower account number, which balance, the balance change,
   the transaction total and the difference. Each links to the loan.
3. **Loan detail** ✅ (asked for 2026-11-09): for each loan, its opening balances, each of the day's transactions
   (type, source, effective date, principal, interest, late fees), and its closing balances. A loan with an
   advice is marked. The nightly interest job writes a transaction for every active loan every day, so
   staff choose which loans to list:
   - **Loans with cash activity** (payments and reversals), the default: the ones to match to the deposit
     and the ACH file
   - **Loans with advices**
   - **Every loan that changed**

   A loan "changed" if it has a transaction that day, its balances differ from the day before, or it has an
   advice. The screen lists the first 200 loans; the PDF lists every loan in the chosen view. The baseline run
   has no loan detail.
4. Downloads: **PDF** of the whole report (with the loan detail as chosen); **CSV** of the advices, of the
   day's transactions, and of the **loan detail** (one row per loan that changed, whatever the view: opening,
   cash, non-cash and closing for each balance, and whether it has an advice).

*Assumed, confirm (2026-11-09):* the default view is loans with cash activity; the loan detail CSV always
holds every loan that changed.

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

## Bills made ✅ (asked for 2026-11-09)

The bills made on one day (their **billed date**), for every lender or one. Bills made by the nightly billing
run and bills re-made by staff that day are both on it (see 02, "BillingStatement").

1. **Summary:** for each lender and bill type (ACH, paper): the number of bills and loans, how many are held,
   and the totals of past due, current due, late fees and total due. Then a total for the day.
2. **Bills:** each bill with its number, borrower account and name, billing group, type, due date, print
   status (with the held reason) and, for a re-made bill, the bill it replaced. Under it, each loan on the bill
   with its loan number, installment, past due, current due, late fees and total due. Each loan number links to
   its bills on the Billing Statements page.
3. Downloads: **PDF** of the whole report; **CSV** with one row per loan on a bill.

The page starts on the most recent day bills were made. The print status shown is today's (a bill made that
day may since have been printed, mailed or replaced).

**Permissions:** anyone who can see the Billing Statements page (its *Billing Statement* fields) can see this
report. Names and account numbers are shown; nothing masked is on it.

*Assumed, confirm (2026-11-09):* the report uses the Billing Statements permission rather than one of its own.
Bills the run **couldn't** make (for example a lender without a bill template) are listed by the billing job
when it runs, but aren't saved, so they aren't on this report yet.

## Disclosures made ✅ (asked for 2026-11-09, R-61)

The Loan Repayment Disclosures made on one day (their **disclosure date**) by the nightly letter run, for every
lender or one (see 02, "RepaymentDisclosure"). New loans, changed terms and staff requests are all on it. A
staff request is on the report for the day the run **made** it, not the day it was asked for.

1. **Summary:** for each lender and reason (new loans, changed terms, staff request): the number of
   disclosures and loans, how many are held, and the totals of amount financed, finance charge and total of
   payments. Then a total for the day.
2. **Disclosures:** each one with its document ID (as printed, `RD-00000012`), borrower account and name,
   billing group, reason, print status (with the held reason), number of payments and first payment date, and
   its APR and Truth in Lending figures. Under it, each loan with its loan number, interest rate, principal,
   interest and fees, APR, amount financed, finance charge and total of payments. Each loan number links to its
   disclosures on the Repayment Disclosures page.
3. How many staff requests are **still waiting** for the next run (any day), with a link to them.
4. Downloads: **PDF** of the whole report; **CSV** with one row per loan on a disclosure.

The page starts on the most recent day disclosures were made. The print status shown is today's.

**Permissions:** anyone who can see the Repayment Disclosures page (its *Repayment Disclosure* fields) can see
this report. Names and account numbers are shown; nothing masked is on it.

*Assumed, confirm (2026-11-09):* the report uses the Repayment Disclosures permission rather than one of its
own. Disclosures the run **couldn't** make (for example a lender without a disclosure template) are listed by
the letters job when it runs, but aren't saved, so they aren't on this report; their loans stay waiting and the
next run tries again.

## Daily user activity reports ✅ (asked for 2026-11-12, R-62 – R-66)

Five reports that answer "what did people change on this day?", each for one **business day** (the same day and
cutoff as cash/non-cash, see above; choosing today shows the day so far). They are built from the audit log
(see 02, "AuditLog") and, for money, from the transaction journal, so they can't disagree with the record.

**Who is listed.** Staff who signed in to the website, and each **API key** (shown as `API: <key name>`). Changes
made by the SYSTEM user (the nightly interest, late fee and letter jobs, and loan loads) are **left out**: the
cash/non-cash report covers those. Revealing a masked value (SSN and so on) isn't an update, so it isn't listed.

**Layout (all five).**
1. **Sort:** by **user** (default: each person's changes in time order) or by **borrower** (each borrower's
   changes together, then time). The *Control* and *Security* reports sort by user or by **kind of record**
   instead, because most of their changes aren't about a borrower.
2. **Summary:** for each user, the number of changes, and (for the loan and person reports) the number of
   borrowers touched. A grand total.
3. **Detail:** one entry per changed record: the time (business time zone), the user, the borrower (account number
   and name) and loan number where there is one, what kind of record, whether it was **added**, **changed** or
   **deleted**, and each field's old and new value. Several fields changed in the same save appear together.
4. Downloads: **PDF** of the whole report, and **CSV** with one row per changed field (one per journal row for
   the financial report).

Values the audit log keeps as `***` (SSN, driver license, bank account numbers, the mail password, the API key's
fingerprint) stay `***` here. Nothing masked is shown.

### 1. Financial updates

Every change a **person or an API key** made to a loan's **principal, interest or late fee balance**, from the
transaction journal (`LoanTransaction`, see 02): payments posted, payments reversed, the recalculations a
backdated payment or reversal causes, late fees waived and (later) balance adjustments. A loan's balances can't
be edited directly (Q-59), so this is the complete list.

Each line: time, user, borrower, loan number, transaction type, source (ACH, check, other) for payments,
**effective date** (a backdated payment shows the earlier date), and the change to principal, interest and late
fees. Totals for each user and for the day. Interest the nightly job accrued and late fees it charged are SYSTEM
changes, so they're not here.

Permission: whoever can see the **Payments** page.

### 2. Demographic updates

Changes to a **person**: name, date of birth, email, driver license state, identity theft claim fields, and their
**addresses** and **phones**. Adds, changes and deletes. An email change shows the old and new address. Changes the
API makes to a borrower's email, address or phone (Q-101) are here under the key's name. Person **notes** are not
included.

Permission: whoever can see the **People** page.

### 3. Other updates

Everything a user or API key changed on a **loan or its paperwork** that isn't money, a demographic or a control
record: payment terms (added, changed or removed, including the payment amount and due dates), loan status, the
borrower and cosigner on a loan, a loan's ACH choice and bank routing number, a loan's billing group, call outcomes,
marking bills, letters and disclosures printed or mailed, marking cash/non-cash advices reviewed, SCRA checks. The
payment and balance fields the system itself keeps (for example a loan's principal balance and next payment due
date, changed by payments) aren't repeated here: the financial report has them.

**Left out:** person notes, and the **Notes** text on a delinquency action (a note is only commentary). Everything
on the other four reports.

Permission: whoever can see the **Loans** page.

### 4. Control record updates

The setup data that other work depends on, added, changed or deleted: **lenders**, **loan programs** and their late
schedule steps, **variable rate** schedules and entries, **system settings**, the **email server** settings, **bill
and letter templates**, **bill messages**, **payment codes** and **billing groups**. The records are named (for
example "Loan program SCH1 › Late fee value") so the report reads without looking anything up.

Permission: an **administrator**, or anyone who can see at least one of the setup pages. Each person sees only the
kinds of record whose own page they can see (Lenders, Loan Programs, Variable Rates, Payment Codes, Bill Messages,
Correspondence Templates, Billing Groups); **system settings** and the **email server** are shown to administrators
only, as they are on the website.

### 5. Security changes

Changes to **who can do what**: users added, switched off, made administrator; each change to a user's **field
permissions** (who, which page and field, old access → new access, including a whole **template applied**); permission
**templates** and their fields; and **API keys**: added, switched on or off, the four access switches, the agency
code. A key's secret is never stored, so it never appears (its fingerprint is shown as `***`); the report shows the
key's name and first characters.

Permission: **administrators only**, like the Users page.

### Assumed, confirm (2026-11-12)

- These reports use the permission of the page they cover (as Bills made does) rather than a permission of their
  own. Anyone who can see People can therefore see which staff changed which person. Say if you'd rather have a
  separate permission for each.
- A business day for the audit-based reports is the cash/non-cash day (cutoff in `BusinessDayCutoff`).
- Deletes are included on every report, flagged as deleted.

## Delinquent loans ✅ (asked for 2026-11-12, R-67)

Every loan that is **past due today**, most late first. It reads each loan's `DaysPastDue`, kept by the nightly
delinquency job (Phase 7), so it stays empty until that job runs. A loan the job treats as current (for example
under the program's minimum past due amount, Q-111) isn't on it. It is today's picture: it can't be run for a past
day.

1. **Filters:** lender (or all), loan type, and **at least N days late** (default 1). Active loans only.
2. **Sort:** by **days past due**, most late first (default) or least late first; ties by amount past due, then
   borrower. The screen lists the first 200 loans; the PDF and CSV list every one.
3. **Aging summary:** for each lender, the number of loans, amount past due and principal in each bucket:
   1–29, 30–59, 60–89, 90–119 and 120+ days. Then a total.
4. **Loans:** for each, the **borrower** (name and account number), **loan number**, lender, **loan type**
   (code and name), **days past due**, **date of first delinquency**, **amount past due**, late fees owed
   (assessed − paid), **principal balance**, **payment info** (scheduled payment, next payment due date, payment
   method, date last paid), and the **last delinquency contact**.
5. **Last delinquency contact:** the most recent late-schedule action on the loan staff or the system **completed**
   (status `DONE`; see 02, "LoanDelinquencyAction"): its date, what it was (call, email, letter) and its
   outcome (for example `CONTACTED`, `LEFT_MSG`, `SENT`). A late fee isn't a contact. "None yet" if there isn't one.
   It also shows how many actions are still waiting (`PENDING`).
6. Downloads: **PDF** and **CSV** with one row per loan.

Permission: whoever can see the **Delinquency Actions** page. Names and account numbers are shown; nothing masked
is on it.

*Assumed, confirm (2026-11-12):* "last delinquency contact" means any completed call, email or letter, whether or
not the borrower was reached. *Date of first delinquency* is whatever the loan holds; how it is set is still Q-114.

## ACH debits extracted (planned: built with the ACH file, Q-72, Q-75)

The ACH debit file isn't built yet. When it is, it gets a report for each day's files, one per lender:

1. **Summary** per file: effective entry date, number of debits and prenotes, total debited, and the file's
   control totals (entry count, entry hash, total debit) so it can be matched to what the bank confirms.
2. **Debits:** each entry with the loan number (or billing group and its loan numbers, with each loan's share),
   borrower account and name, routing number, the **last 4 digits only** of the bank account, amount and
   effective entry date. Prenotes listed separately.
3. **Not debited:** loans on ACH that were due a debit but weren't in the file, with the reason (for
   example, waiting for the prenote).
4. Downloads: PDF and CSV, as for the other reports.

Which loans are "due a debit", and whether the payment posts when the file is made or on its effective date
(Q-75), are decided with the ACH file.

## Other reports this makes possible (not yet specified)

All are queries over the journal and snapshots, so they come cheaply once cash/non-cash exists:

- Daily payment register: cash posted by date, source and lender
- Reversals and ACH returns register, with return codes
- Interest accrual summary: by lender and program, daily and month to date
- Portfolio trial balance as of any business day, by lender
- Loan load summary, from the batch log
