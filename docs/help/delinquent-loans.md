# Delinquent Loans Report

The delinquent loans report lists every active loan that is past due right now, most late first. Use it to
decide which borrowers to call first and to see who has already been contacted.

## Before you start

- You need permission to see the **Delinquency Actions** page. Anyone who can see it can see this report, under
  **Reports** in the left menu as **Delinquent loans**. Ask an administrator if it's missing.
- The report reads each loan's **days past due**, which the nightly delinquency job keeps up to date. Until that
  job is running, the report says *"No loans are past due."*
- It shows today's picture. It can't be run for a past day.

## How to view the report

1. In the left menu, under **Reports**, click **Delinquent loans**. It opens showing every past-due loan.
2. To narrow it, choose a **Lender**, a **Loan type**, or a number in **Days late, at least**.
3. In **Sort**, choose **Most late first** or **Least late first**.
4. Click **Show report**.

## How to read the aging summary

The **Aging summary** has one line for each lender and a **Total** line. Each column is an age group: **1–29 days**,
**30–59**, **60–89**, **90–119** and **120+**. Each box shows how many loans are in the group, then the total
amount past due.

## How to read the loans

Each line is one loan:

- **Days**: days past due. Loans with the same days are shown largest amount first.
- **Borrower**: name and account number. **Loan**: the loan number (click it to open the loan) and its lender.
- **Loan type**: the code and name of the loan program.
- **Past due** and **Late fees** (assessed, less paid), and **Principal**.
- **Payment**: the scheduled monthly payment. **Next due**, **Method** (ACH or Paper bill) and **Last paid**.
- **Last contact**: the most recent call, email or letter that was completed, with its date and outcome (for
  example *2026-11-05 Call, contacted*). *None yet* means nobody has tried. *N waiting* means that many
  actions are still to be done. A late fee isn't counted as a contact.

The screen shows the first 200 loans. The PDF and CSV have every loan.

## How to download the report

With a report showing, click one of the buttons above it:

- **Download PDF**: the whole report.
- **Download CSV**: one row per loan, for Excel. Greyed out when no loan is past due.

## Good to know

- A loan the delinquency job counts as current (for example, under its program's minimum past due amount) isn't
  listed.
- "Last contact" counts a call whether or not the borrower was reached; the outcome tells you which.
