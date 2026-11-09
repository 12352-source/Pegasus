# Disclosures Made Report

The disclosures made report lists the Loan Repayment Disclosures the nightly run made on one day, for every
lender or just one. Use it to check the night's run: how many disclosures were made and why, how many are held,
and what they told borrowers.

![The Disclosures made report for one day](images/disclosures-made.png)

## Before you start

- You need permission to see the **Repayment Disclosures** page. Anyone who can see it can see this report,
  under **Reports** in the left menu as **Disclosures made**. Ask an administrator if it's missing.
- Disclosures are made by the nightly run: for new loans, for changed payment terms, and for ones staff asked
  for. A disclosure staff ask for shows on the report for the day the run **made** it, not the day it was asked
  for.

## How to view a day's report

1. In the left menu, under **Reports**, click **Disclosures made**.
2. In **Disclosure date**, choose the day. It starts on the most recent day disclosures were made.
3. In **Lender**, choose a lender, or leave **All lenders**.
4. Click **Show report**.

If none were made that day you see *"No repayment disclosures were made on this day."*

If staff have asked for disclosures that the run hasn't made yet, you see how many are waiting. Click **See
them** to list them on the **Repayment Disclosures** page.

## How to read the summary

The **Summary** table has one line for each lender and reason, then a **Total** line:

- **Reason**: **New loans**, **Changed terms** or **Staff request**.
- **Disclosures**: how many were made.
- **Loans**: how many loans are on them. A billing group's loans share one disclosure.
- **Held**: how many were held from the print folder, usually for an address problem.
- **Amount financed**, **Finance charge** and **Total of payments**: the Truth in Lending figures, added up.

## How to read the disclosures

The **Disclosures** table has one shaded line for each disclosure, with its loans below:

- **Document**: the document ID printed on the disclosure (for example *RD-00000012*) and the lender code.
- **Borrower**: name and account number, the billing group if it has one (click it to open the group), and the
  number of payments and the first payment date.
- **Reason** and **Print status**. A held disclosure shows why it was held.
- On the shaded line, the disclosure's totals and its **APR**. On each loan's line, its **Rate**, **Principal**,
  **Interest and fees**, **APR**, **Amount financed**, **Finance charge** and **Total of payments**.

Click a loan number to see its disclosures on the **Repayment Disclosures** page, where you can open the PDF or
mark it printed or mailed.

The print status is today's: a disclosure made that day may since have been printed or mailed.

## How to download the report

With a report showing, click one of the buttons above it:

- **Download PDF**: the whole report.
- **Disclosures (CSV)**: one row per loan on a disclosure, for Excel. Greyed out when there are none.

Files are named with the day and the lender code, for example *disclosures-made-2026-11-09-ABC.pdf*, or *all*
for every lender.

## Good to know

- Disclosures the run **couldn't** make (for example, a lender without a disclosure template) aren't on this
  report. Their loans stay waiting, and the run tries again each night.
- To work held disclosures, search the **Repayment Disclosures** page with **Status** **HELD**.
