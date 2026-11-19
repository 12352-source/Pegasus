# Billing Statements

This page lists the monthly bills Pegasus has made. Use it to find a borrower's bill, open its PDF, mark bills
printed and mailed, work through **held** bills, and **re-make** a bill after something on it has been fixed.
Bills are made automatically each night; you don't create them here.

![The Billing Statements page with search results](images/billing-statements.png)

## Before you start

- You need to see the **Billing Statement** fields to open the page. To open a bill's PDF you need **Billing
  Statement › Pdf Content** set to at least **I**.
- To mark bills printed or mailed you need **Billing Statement › Print Status** set to **U**.
- To re-make a bill you need **Billing Statement › Add new records**.
- Bills are never edited or deleted by anyone. Ask an administrator if a button is missing.

## How bills are made

Each night the billing run makes the bills due that day:

1. For every **active** loan, it finds the next due date and makes the bill a set number of days before it:
   the loan program's **Bill days before due** (usually 21).
2. A loan is billed with the rest of its **billing group** on one bill. Every active loan is in a group, so a loan
   alone in its group gets a bill of its own. The bill's return stub shows the group after the account number and
   role, like `0000012345-B-50`.
3. The bill shows each loan's past due, current due and late fees, and the payments processed since the
   previous bill. A loan that's paid ahead still gets a bill, saying *"No payment is due this month..."*.
4. An ACH bill says when the debit will be taken and the last 4 digits of the bank account, and asks the
   borrower not to send a payment.
5. The bill is filled in from the lender's bill template, saved, and put in the print folder with print
   status **READY**.

If a night is missed, the next run catches up, as long as the due date hasn't passed. A loan is never billed
twice for the same due date.

## Before a lender's first bill

A lender gets no bills until all of these are in place:

- On the **Lenders** page, **Billing** tab: a **Payment mailing address** and a **Bill template**.
- The bill template is uploaded and switched on (under **Correspondence Templates** in the menu).
- If any borrower has more than 8 loans on one bill, the template has the page-number fields.
- Check each loan program's **Bill days before due** on the **Loan Programs** page (it starts at 21).

It's worth also filling in the lender's **Website**, **Bill reference code** and **Borrower call center
phone**: they print on the bill, and are blank if missing. A bill that can't be made is tried again each night
once the problem is fixed, as long as its due date hasn't passed.

## How to find a bill

1. In the left menu, open **Billing** and click **Billing Statements**.
2. Fill in any of: **Borrower account**, **Loan number**, **Lender**, **Billed from** / **to** dates, or
   **Print status**.
3. Click **Search**.

The newest bills come first. If you see *"Showing the newest 500. Narrow the search to see older ones."*, add
more to the search. From a loan on the **Loans** page, **Payments** tab, click **This loan's monthly bills**
to jump here. A group's bill shows **group** and its number, which links to the **Billing Groups** page.

## How to open a bill's PDF

1. Find the bill and click **PDF**.

The PDF is exactly what was mailed (or will be). It can't be changed.

## How to mark bills printed and mailed

1. After printing a bill from the print folder, find it and click **Mark printed**. You see *"Bill ...
   marked printed."*
2. After it's mailed, click **Mark mailed**.

Tip: search by **Print status** **READY** to see what still needs printing.

## How to handle held bills

A **HELD** bill was made and saved, but **not** put in the print folder. The reason shows next to the status:

- *"The borrower has no address."*
- *"The borrower's address is marked returned mail."* (or *bad mail*)
- *"It couldn't be written to the print folder: ..."*

To work them:

1. Search with **Print status** set to **HELD**.
2. Fix the reason. For an address, update the borrower on the **People** page.
3. Back here, click **Re-make** on the bill, then **Yes, re-make as of today**.

## How to re-make a bill

Re-make a bill when something on it was wrong: a fixed address, or a payment posted to the wrong loan.

1. Find the bill and click **Re-make**.
2. Click **Yes, re-make as of today** (or **No**). You see *"Bill ... re-made as bill ..."*

The new bill is for the same loans and due date, but uses today's balances, address, message and template.
It gets a new bill number and goes to the print folder like any other. The old bill stays on file, marked
**REPLACED**, and can't be re-made or marked again.

## Good to know

- **Print statuses:** **READY** in the print folder, **PRINTED**, **MAILED**, **HELD** not put in the folder,
  **REPLACED** re-made as a newer bill.
- A held or replaced bill can't be marked printed or mailed: *"This bill is held. Fix the borrower's address,
  then re-make it."* or *"... Use the bill that replaced it."*
- Re-making a held bill whose address still isn't fixed makes another held bill.
- A loan that's been paid off since the bill was made is still on the re-made bill, with nothing due.
- **Type** is **ACH** (automatic debit) or **Paper**, from the payment method on the day the bill was made.
- Changing a loan, message or template doesn't change bills already made. Re-make the bill if it needs to go
  out again.
