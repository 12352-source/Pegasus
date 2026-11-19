# Cash / Non-Cash Report

The cash / non-cash report is a daily check, **one report per lender**, that every change to a loan's principal,
interest and late fees is explained by a transaction. It lists the day's cash (payments and reversals) and
non-cash activity (interest, late fees and so on), and flags anything that doesn't add up as an **advice**.

![The Cash / non-cash report for one lender and business day](images/cash-non-cash.png)

## Before you start

- You need permission to see the report. It's listed in the left menu under **Reports** as **Cash / non-cash**
  only for people who have it. Ask an administrator if it's missing.
- To mark advices reviewed, you also need update access to the report's **Status** and **Review Note** fields.
  Without it, open advices just show **Open**.
- The report comes from the **end-of-day job**, which runs every day just after the business day ends. Until it
  has run once, the page says *"The end-of-day job hasn't run yet, so there's no report."*
- The business day ends at the **Business day cutoff** time set by an administrator on the **Settings** page.
  Anything posted after the cutoff counts for the next business day.

## How to view a day's report

1. In the left menu, under **Reports**, click **Cash / non-cash**.
2. In **Business day**, choose the day. The newest day is at the top. Days that have advices show how many,
   for example *2026-11-04 (3 advices)*.
3. In **Lender**, choose the lender.
4. Click **Show report**.

The heading shows the lender, the business day and the day it's compared with.

At the top of the report you see one of these:

- *"No advices: every balance change is explained by a transaction."* All is well.
- *"... advice(s). An advice should never happen: it means something went wrong."* Review each loan listed under
  **Advices** (see below).
- A note that this is the **first (baseline) run**. That run only recorded the balances. Checking starts with
  the next business day.

## How to read the summary

The **Summary** table has columns for **Count**, **Principal**, **Interest**, **Late fees**, **Returned payment fees** and **Skip tracing fees**:

1. **Opening balances**: the lender's totals at the end of the previous business day that was checked.
2. One line for each kind of activity during the day:
   - **Cash** lines are **Payments** and **Payment reversals**, split by source (**ACH**, **Check**, **Other**), so
     you can match them to the bank deposit and the ACH file.
   - **Non-cash** lines are **Loans loaded**, **Interest accrued**, **Recalculated (backdated changes)**,
     **Late fees charged**, **Fees waived**, **Returned payment and skip tracing fees charged** and **Adjustments**. The two newer fee balances are checked like the others, and an advice names them **RETURNED** or **SKIPTRACE**.
3. **Closing balances**: the lender's totals at the end of this business day.

Opening balances plus the day's activity should equal the closing balances. If they don't, the page says so,
and the advices explain the difference. All amounts, interest too, are to the cent.

Days checked before 2026-11-09, when interest changed to whole cents, can be a few cents off with no advices.
Their old interest figures were rounded one by one afterwards. The page says so on those days; nothing is wrong.

## How to review an advice

Each advice is one balance (principal, interest or late fee) on one loan that didn't add up. The **Advice**
column says which kind:

- **Balance changed, no transaction**: the balance changed and nothing explains it.
- **Transaction, no balance change**: there are transactions, but the balance didn't change.
- **Amounts differ**: the balance changed, but by a different amount than the transactions.

The **Balance change**, **Transactions** and **Difference** columns show the amounts.

1. Click the **Loan** number to open the loan and find out what happened.
2. Back on the report, type what caused it in the **What caused it** box in the **Review** column.
3. Click **Mark reviewed**. You see *"Advice marked reviewed."*

The **Review** column then shows *Reviewed by* your name, the date and time, and your note. A note is required:
without one you see *"Write down what caused the advice before marking it reviewed."* Notes can be up to 1000
characters. A reviewed advice can't be changed or reviewed again.

## How to see each loan's detail

Under the summary and advices, **Loan detail** lists loans one by one. For each loan you see:

1. **Opening balances**: its principal, interest and late fees at the end of the previous business day checked.
2. Each of the day's transactions on it, marked **Cash** or **Non-cash**, with its source and effective date.
3. **Closing balances**: its balances at the end of this business day.

Opening balances plus the transactions should equal the closing balances. A loan with an advice is marked
**advice**. Click the loan number to open the loan.

Interest is charged on every active loan every day, so nearly every loan changes. Use **Show** to choose
which loans are listed:

- **Loans with cash activity** (the first choice): loans with a payment or reversal, to match to the bank
  deposit and the ACH file.
- **Loans with advices**.
- **Every loan that changed**.

Next to it you see how many loans are listed, for example *"12 of 840 loans that changed."* The page lists the
first 200; download the PDF or the loan detail CSV to see them all. The baseline run has no loan detail.

## How to download the report

With a report showing, click one of the buttons above it:

- **Download PDF**: the whole report, with the loan detail for the loans chosen in **Show**.
- **Advices (CSV)**: the advices, with their review status and notes, for Excel. Greyed out when there are none.
- **Transactions (CSV)**: every transaction the report covers, with its type, source, effective date, posted
  time and amounts. Greyed out for the baseline run.
- **Loan detail (CSV)**: one row per loan that changed, whatever **Show** is set to: its opening, cash,
  non-cash and closing amounts for principal, interest and late fees, and whether it has an advice. Greyed out
  for the baseline run.

Files are named with the business day and the lender code, for example *cash-non-cash-2026-11-04-ABC.pdf*.

## Good to know

- **An advice should never happen.** Every change to a balance is supposed to write a transaction. An advice
  means something went wrong, such as a change that wasn't saved completely or a fault in the system. Report it
  so it can be fixed.
- While any advice is open, a warning with a **Review them** link shows on the **Home** page for everyone who
  can see the report.
- Advices are never deleted. They stay on the report with who reviewed them and why.
- A **backdated** payment or reversal changes interest on past days. It shows on the report for the day it was
  **posted**, as *Recalculated (backdated changes)*. A past day's report never changes.
- Transactions that cancel each other out on the same day, such as a payment and its reversal, are fine.
- If the end-of-day job didn't run for a day, that day isn't in the **Business day** list. The next run covers
  all the missed days together.
- The report shows every lender to everyone who can see it.
