# Bills Made Report

The bills made report lists the monthly bills made on one day, for every lender or just one. Use it to check
the night's billing run: how many bills went out, how many are held, and how much was billed.

![The Bills made report for one day](images/bills-made.png)

## Before you start

- You need permission to see the **Billing Statements** page. Anyone who can see it can see this report, under
  **Reports** in the left menu as **Bills made**. Ask an administrator if it's missing.
- Bills are made by the nightly billing run, or re-made by staff on the **Billing Statements** page. Both show
  on the report for the day they were made.

## How to view a day's report

1. In the left menu, under **Reports**, click **Bills made**.
2. In **Billed date**, choose the day. It starts on the most recent day bills were made.
3. In **Lender**, choose a lender, or leave **All lenders**.
4. Click **Show report**.

If no bills were made that day you see *"No bills were made on this day."*

## How to read the summary

The **Summary** table has one line for each lender and bill type (**ACH** or **Paper**), then a **Total** line:

- **Bills**: how many bills were made.
- **Loans**: how many loans are on them. A billing group's loans share one bill.
- **Held**: how many bills were held from the print folder, usually for an address problem.
- **Past due**, **Current due**, **Late fees** and **Total due**: what the bills ask for.

## How to read the bills

The **Bills** table has one shaded line for each bill, with the loans on it below:

- **Bill**: the bill number and the lender code.
- **Borrower**: name and account number, and the billing group if it has one (click it to open the group).
- **Type**, **Due**, and **Print status**. A held bill shows why it was held. A re-made bill shows the bill
  it replaces.
- Each loan's **Installment**, **Past due**, **Current due**, **Late fees** and **Total due**. Click a loan
  number to see its bills on the **Billing Statements** page, where you can open the PDF or re-make a bill.

The print status is today's: a bill made that day may since have been printed, mailed or re-made.

## How to download the report

With a report showing, click one of the buttons above it:

- **Download PDF**: the whole report.
- **Bills (CSV)**: one row per loan on a bill, for Excel. Greyed out when there are no bills.

Files are named with the day and the lender code, for example *bills-made-2026-11-09-ABC.pdf*, or *all* for
every lender.

## Good to know

- Bills the run **couldn't** make (for example, a lender without a bill template) aren't on this report. The
  billing run tries them again each night until the due date passes. See the **Billing Statements** guide,
  "Before a lender's first bill".
- To work held bills, search the **Billing Statements** page with **Print status** **HELD**.
