# Bill Templates

A bill template is the PDF form that every monthly bill is printed from. It has named boxes (form fields), and
each night Pegasus fills them with the borrower's and loans' figures, then flattens the PDF so it can't be
edited. In the left menu this page is under **Correspondence Templates**; its heading is **Bill templates**.

![The Bill templates page with the template list and the upload form](images/bill-templates.png)

## Before you start

- You need to see the **Correspondence Template** fields to open the page.
- To upload a **new** template you need **Correspondence Template › Add new records**. To replace an existing
  template's PDF you need **Pdf Template**, **Pdf File Name** and **Description** set to **U**. To switch a
  template on or off you need **Is Active** set to **U**. Ask an administrator if a button is missing.
- You need the PDF itself, with its form fields named exactly as listed under **Field names** below. See
  **How to make a template in Adobe Acrobat**.
- After uploading, each lender picks its template on the **Lenders** page, **Billing** tab.

## How to make a template in Adobe Acrobat

1. Open the bill design (a PDF) in Adobe Acrobat (the paid version, not Reader).
2. Click **All tools** (or **Tools**), then **Prepare a form**, and start the form.
3. Acrobat may add fields it guesses on its own. **Delete or rename every one of them**: a PDF with any field
   name that isn't in the list below is refused.
4. Add a **text field** for each value the bill should print, sized to fit the space.
5. Double-click the field to open its **Properties**. On the **General** tab, type the **Name** exactly as
   listed below, for example `Bill.Account.Number`. Capitals and dots matter: `bill.account.number` is
   refused.
6. Save the PDF.

Tips:
- The design has **two pages**: the bill page (summary, 8 loan rows and the payment coupon) and the
  information page (messages and contact details).
- You don't need every field. Only the five **required** fields must be there; any others you leave out
  print blank.
- Add the two page-number fields if any borrower might have more than 8 loans on one bill (see **Good to
  know**).
- Don't type the values themselves in the design (for example fixed "PAGE 1 OF 2" text). Use the field.

## How to upload a new template

1. In the left menu, click **Correspondence Templates**.
2. Under **Upload a template**, type a **Template code** (1 to 20 letters, digits, - or _; saved in
   capitals) that isn't already in the list.
3. Optionally type a **Description**, such as which lenders it's for.
4. Under **PDF file**, choose the PDF (at most 10 MB).
5. Click **Upload**. You see *"Bill template ... saved."*

Under **What was found in** *(file name)*, the page shows how many pages the PDF has, and either *"It has
every bill field."* or the optional fields it doesn't have, which will be left blank. Check that list: a
field you meant to add but misspelled would be refused, not listed here.

## How to replace a template's PDF

1. Under **Upload a template**, type the **existing** template code.
2. Type the **Description** again (what you type replaces the old one; blank clears it).
3. Choose the new PDF and click **Upload**.

The template's **Version** goes up by 1. Bills already made keep the PDF they were made from. Lenders using
the template get the new PDF from the next billing run.

## How to check or download a template

The list shows each template's **Description**, **File**, **Version**, how many **Fields** it has, which
lenders it's **Used by**, and whether it's **Active**. Click **Download** to save a copy of the PDF.

## How to switch a template off or on

1. Click **Switch off** next to the template. You see *"... switched off. Lenders using it can't be billed
   until they have an active template."*
2. To use it again, click **Switch on**.

## Field names

The five **required** fields are marked ✔. Fields ending `.Page2` are the same value printed on the
information page; `.Coupon` is the payment coupon.

| Group | Field name | What it prints |
|-------|-----------|----------------|
| Pages | `Bill.Statement.PageNumber`, `Bill.Statement.PageNumber.Page2` | PAGE 1 OF 2, and so on |
| Header | `Bill.Customer.Name`, `Bill.Customer.Name.Page2` | Borrower's name: first, middle initial, last, Jr/Sr/II |
| Header | `Bill.Account.Number` ✔, `….Coupon`, `….Page2` | Account number and role code, e.g. 0000012345-B |
| Header | `Bill.Statement.DateBilled`, `….Page2` | Date the bill was made |
| Header | `Bill.Statement.DateDue` ✔, `….Coupon`, `….Page2` | Due date |
| Summary | `Bill.Summary.LastPaymentDate` | Latest payment date since the last bill (blank if none) |
| Summary | `Bill.Summary.PrincipalPaid`, `.InterestPaid`, `.FeesPaid`, `.PaymentsReceived` | Payments since the last bill |
| Summary | `Bill.Summary.BillType` | AUTOMATIC DEBIT or PAPER BILL |
| Summary | `Bill.Summary.AmountPastDue`, `.CurrentDue`, `.LateFees` | The bill's totals |
| Summary | `Bill.Summary.PrincipalInterestDue` | Past due + current due |
| Summary | `Bill.Summary.TotalAmountDue` ✔ | Total due |
| Loan rows | `Bill.Loans.Loan1.LoanNumber` ✔ … `Bill.Loans.Loan8.LoanNumber` | Loan number |
| Loan rows | `Bill.Loans.Loan1.Program` … `Loan8.Program` | Loan program name |
| Loan rows | `….Status` | Loan status, e.g. ACTIVE |
| Loan rows | `….Owner` | Lender's name |
| Loan rows | `….MonthlyInstallment` | Scheduled payment for this due date |
| Loan rows | `….InterestRate` | Interest rate, e.g. 5.125% |
| Loan rows | `….Balance` | Principal balance |
| Loan rows | `….AmountPastDue`, `….TotalAmountDue` | This loan's past due and total due |
| Payment | `Bill.Payment.PaymentAmount` | Blank on a paper bill; AUTOMATIC DEBIT on an ACH bill |
| Payment | `Bill.Customer.MailingAddress` ✔ | Borrower's address, one line per address line |
| Payment | `Bill.Payment.MailingAddress` | Lender's payment mailing address |
| Payment | `Bill.Payment.RoutingCode` | Lender's bill reference code |
| Messages | `Bill.Messages.Title`, `Bill.Messages.Body` | The bill message (blank if none) |
| Messages | `Bill.Messages.AdditionalInstructions` | ACH debit notice, or "No payment is due this month…" |
| Servicer | `Bill.Servicer.Phone` | Lender's borrower call center phone |
| Servicer | `Bill.Servicer.Website` | Lender's website |

Each loan row has all nine fields for Loan1 to Loan8, for example `Bill.Loans.Loan3.Balance`. Rows for loans
the bill doesn't have are left blank. Amounts print as $1,234.56, dates as MM/DD/YYYY.

## Good to know

- **Refused uploads:** *"The PDF has fields a bill doesn't fill (check the spelling): ..."* lists the wrong
  names. *"The PDF needs these fields: ..."* lists missing required ones. Fix the PDF in Acrobat and upload it
  again.
- **More than 8 loans.** A bill with 9 to 16 loans prints the bill page twice (loans 1–8, then 9–16), then the
  information page. That needs the page-number fields. Without them the page warns *"Without the page-number
  fields (Bill.Statement.PageNumber and Bill.Statement.PageNumber.Page2), bills with more than 8 loans can't
  be made."* Bills with up to 8 loans still work.
- **Switched-off templates stop bills.** A lender whose template is switched off gets no bills until it has
  an active one. Bills that are due are made on a later night once it's fixed, as long as the due date hasn't
  passed.
- A template code that belongs to an email or letter template can't be used for a bill template.
- Long values are shrunk to fit their box; addresses and messages wrap onto several lines.
