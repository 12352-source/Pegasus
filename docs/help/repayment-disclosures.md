# Repayment Disclosures

This page lists the **Loan Repayment Disclosures** (the *Loan Conversion to Repay* letter) Pegasus has made.
Each one tells the borrower what they owe, the interest rate and APR, the finance charge and total of payments,
and the repayment schedule, with a page listing the loans it covers. Use this page to find a borrower's
disclosure, open its PDF, mark disclosures printed and mailed, and work through **held** ones. Disclosures are
made automatically each night; staff can also ask for one on the **Loans** page.

![The Repayment Disclosures page with search results](images/repayment-disclosures.png)

## Before you start

- You need to see the **Repayment Disclosure** fields to open the page. To open a disclosure's PDF you need
  **Repayment Disclosure › Pdf Content** set to at least **I**.
- To mark disclosures printed or mailed you need **Repayment Disclosure › Status** set to **U**.
- To ask for a disclosure (on the Loans page) you need **Repayment Disclosure › Add new records**.
- Disclosures are never edited or deleted by anyone. Ask an administrator if a button is missing.

## When a disclosure is made

The nightly letter run makes a disclosure:

1. **When loans are added** (by a loan load or on the Loan Entry page). New loans for the same borrower and
   lender added since the last run share **one** disclosure (up to 16 loans).
2. **When payment terms are saved** on a loan (on the Payment Terms page or the Loans page's Payment terms tab).
3. **When staff ask for one** on the Loans page: it shows here as **REQUESTED** until that night's run makes it.

A loan in a **billing group** gets one disclosure for the group's loans **that use the same disclosure
template**, whichever loan's terms changed. If the group's programs use different templates, the group gets one
disclosure per template. Other loans whose terms change get one of their own. After a disclosure is made, the loans' terms show
**sent** in the Payment Terms page's **Disclosure** column.

The disclosure is filled in from the loan program's **Repayment disclosure template**, saved, and put in the print
folder with status **READY**. It's mailed to the **borrower** at their primary address.

## How the figures are worked out

On the night it's made, each loan's payment terms are played forward by the payoff check (see the **Payment
Terms** guide): each payment made on its due date, interest charged day by day, at the loan's current rate.

- **Amount paid to you** is the loans' principal. **Initial finance charges** is their unpaid interest and late
  fees. **Amount financed** (and **Total loan amount**) is the two together: everything owed today.
- **Total of payments** is every scheduled payment, including a smaller last one. **Finance charge** is total
  of payments − amount financed: the interest the schedule will charge.
- **APR** is worked out from all the loans' payments together.
- **Interest rate** is the loans' rate, or *Varies – see page 2* when their rates differ.
- The **repayment schedule** adds up the loans' payments month by month: for example, *119 payments of $150.00*
  then *1 payment of $96.12*. When one loan pays off sooner, the amount steps down. It has up to 6 lines; the
  last line covers the rest with the range of amounts.
- **Rate description** and **Fees** are written from the loans' programs: fixed or variable, any ACH discount,
  and the late fee. **Additional repayment terms** and **Additional loan information / notices** are the
  program's text (Loan Programs page).
- Page 2 lists each loan's principal balance, past due and total due for the next payment due date.

Because the figures are worked out on the night it's made, they can differ from the Payment Terms page's by a
day's interest.

## Before a lender's first disclosure

A loan program gets no disclosures until all of these are in place:

- The disclosure template is uploaded with **Used for** set to **Repayment disclosure** (under
  **Correspondence Templates** in the menu) and switched on.
- On the **Loan Programs** page, **Repayment disclosure** section: the **Repayment disclosure template** is
  chosen.

It's worth also filling in the lender's address, **Website** and **Borrower call center phone**, and each
program's disclosure text. A disclosure that can't be made is tried again each night once the problem is fixed.

## How to find a disclosure

1. In the left menu, open **Billing** and click **Repayment Disclosures**.
2. Fill in any of: **Borrower account**, **Loan number**, **Lender**, **Made from** / **to** dates, or
   **Status**.
3. Click **Search**.

The newest come first. From a loan on the **Loans** page, **Payment terms** tab, click **This loan's repayment
disclosures** to jump here. A group's disclosure shows **group** and its number, which links to the **Billing
Groups** page. **Reason** says why it was made: **New loans**, **Changed terms** or **Staff request**.

## How to open a disclosure's PDF

1. Find the disclosure and click **PDF**.

The PDF is exactly what was mailed (or will be). It can't be changed. A **REQUESTED** disclosure has no PDF yet.

## How to mark disclosures printed and mailed

1. After printing a disclosure from the print folder, find it and click **Mark printed**. You see *"Disclosure
   RD-... marked printed."*
2. After it's mailed, click **Mark mailed**.

Tip: search by **Status** **READY** to see what still needs printing.

## How to handle held disclosures

A **HELD** disclosure was made and saved, but **not** put in the print folder. The reason shows next to the
status, for example *"The borrower's address is marked returned mail."*

1. Search with **Status** set to **HELD**.
2. Fix the reason. For an address, update the borrower on the **People** page.
3. On the **Loans** page, open the loan, click the **Payment terms** tab, then **Ask for a repayment
   disclosure**. Tonight's run makes a new one.

## Good to know

- **Statuses:** **REQUESTED** asked for, made tonight; **READY** in the print folder; **PRINTED**; **MAILED**;
  **HELD** not put in the folder.
- A requested or held disclosure can't be marked printed or mailed.
- A loan whose terms no longer pay it off (for example, after late fees) gets no disclosure. The job log says
  *"Loan ...'s payment terms no longer pay it off"*; fix the terms on the Payment Terms page, which makes a new
  one.
- The **Document ID** printed on page 2 (for example RD-00000042) is the number shown on this page.
- Changing a loan, program or template doesn't change disclosures already made.
