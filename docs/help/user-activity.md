# User Activity Reports

The user activity reports answer "what did people change on this day?" There are five, one for each kind of
change. Use them to review the day's work, answer a borrower's question about who changed something, or check
that changes to setup data and permissions were intended.

| Report | What it lists |
|--------|---------------|
| **Financial updates** | Every change to a loan's principal, interest or late fees: payments posted, payments reversed, recalculations after a backdated payment, waived late fees |
| **Demographic updates** | Changes to a person: name, date of birth, email, addresses and phones |
| **Other updates** | Everything else on loans and their paperwork, such as payment terms, a loan's status, ACH choice or billing group, and call outcomes |
| **Control record updates** | Setup data: lenders, loan programs and their late schedules, variable rates, settings, the email server, bill and letter templates, bill messages, payment codes and billing groups |
| **Security changes** | Users, field permissions, permission templates and API keys |

## Before you start

- Each report is under **Reports** in the left menu, shown to people who can see the page it covers: **Financial
  updates** needs the **Payments** page, **Demographic updates** the **People** page, **Other updates** the
  **Loans** page, and **Control record updates** any setup page (you only see the records of pages you can
  see). **Security changes** is for administrators only. Ask an administrator if one is missing.
- Changes made by the nightly jobs (interest, late fees, letters) and by loan loads aren't listed. The
  **Cash / Non-Cash Report** covers those.
- **Notes** aren't on any of these reports.

## How to view a day's report

1. In the left menu, under **Reports**, click the report you want.
2. In **Business day**, choose the day. It starts on the last day that has ended. Choosing today shows the day so
   far.
3. In **Sort**, choose **By user** or **By borrower**. (The control and security reports sort **By user** or
   **By kind of record**.)
4. Click **Show report**.

A business day ends at the cutoff time an administrator sets in **Settings** (**Business day cutoff**), the same
day as the Cash / Non-Cash Report. If nothing was changed you see *"Nothing was changed on this day."*

## How to read the report

- **Summary by user**: for each person (or API key, shown as *API: its name*), how many changes they made and how
  many borrowers they touched. The financial report also totals principal, interest and late fees.
- **Changes**: one line for each record changed, grouped under the user or borrower you sorted by. It shows the
  time, who, the borrower and loan (click the loan number to open it), what kind of record, and:
  - *Changed*: each field with its old value and its new value (`Email: old → new`).
  - *Added* or *Deleted*: click **N fields** to see the values.
- **Transactions** (financial report): each line is one change to the loan's balances, with the type, the
  **effective date** (a backdated payment shows the earlier date) and the change to principal, interest and late
  fees. A payment that reduces what is owed shows negative amounts.
- Values that must stay private (SSN, driver license, bank account numbers, passwords) show as `***`.
- Permission changes are combined: one line for each user or template, listing every field's old and new access.

The screen shows the first 300 lines. The PDF and CSV have all of them.

## How to download the report

With a report showing, click one of the buttons above it:

- **Download PDF**: the whole report.
- **Download CSV**: one row for each changed field (each transaction for the financial report), for Excel.

Files are named with the report and the day, for example *demographic-updates-2026-11-12.pdf*.

## Good to know

- Each change is the record of a single save. A payment's effect on the loan's balances and due date appears on
  the financial report, not on **Other updates**.
- Revealing a masked value (such as an SSN) isn't a change, so it isn't listed.
- API keys can only change a borrower's email, address, phones and ACH details (see **API Clients**). Those show
  on the **Demographic updates** and **Other updates** reports under the key's name.
