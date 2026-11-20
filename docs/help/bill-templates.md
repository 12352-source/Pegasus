# Bill and Letter Templates

A template is the PDF form that the **monthly bills** or the **repayment disclosure** letters are printed from.
It has named boxes (form fields), and each night Pegasus fills them with the borrower's and loans' figures,
then flattens the PDF so it can't be edited. In the left menu this page is under **Controls**, as **Correspondence Templates**;
its heading is **Bill and letter templates**.

![The Bill and letter templates page with the template list and the upload form](images/bill-templates.png)

## Before you start

- You need to see the **Correspondence Template** fields to open the page.
- To upload a **new** template you need **Correspondence Template › Add new records**. To replace an existing
  template's PDF you need **Pdf Template**, **Pdf File Name** and **Description** set to **U**. To switch a
  template on or off you need **Is Active** set to **U**. Ask an administrator if a button is missing.
- You need the PDF itself, with its form fields named exactly as listed under **Field names** (bills) or
  **Repayment disclosure field names** below. See
  **How to make a template in Adobe Acrobat**.
- After uploading, each lender picks its bill template on the **Lenders** page, **Billing** tab, and each loan
  program picks its repayment disclosure template on the **Loan Programs** page (**Repayment disclosure**
  section). Programs of one lender can use different disclosure templates.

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
- A bill design has **two pages**: the bill page (summary, 8 loan rows and the payment coupon) and the
  information page (messages and contact details).
- You don't need every field. Only the **required** fields (marked ✔) must be there; any others you leave out
  print blank.
- Add the two page-number fields if any borrower might have more than 8 loans on one bill (see **Good to
  know**).
- Don't type the values themselves in the design (for example fixed "PAGE 1 OF 2" text). Use the field.

## How to upload a new template

1. In the left menu, open **Controls** and click **Correspondence Templates**.
2. Under **Upload a template**, choose what it's **Used for**: **Monthly bill** or **Repayment disclosure**.
3. Type a **Template code** (1 to 20 letters, digits, - or _; saved in
   capitals) that isn't already in the list.
4. Optionally type a **Description**, such as which lenders it's for.
5. Under **PDF file**, choose the PDF (at most 10 MB).
6. Click **Upload**. You see *"Monthly bill template ... saved."* (or *"Repayment disclosure template ... saved."*)

Under **What was found in** *(file name)*, the page shows how many pages the PDF has, and either *"It has
every field."* or the optional fields it doesn't have, which will be left blank. Check that list: a
field you meant to add but misspelled would be refused, not listed here.

## How to replace a template's PDF

1. Under **Upload a template**, choose the same **Used for** and type the **existing** template code.
2. Type the **Description** again (what you type replaces the old one; blank clears it).
3. Choose the new PDF and click **Upload**.

The template's **Version** goes up by 1. Bills and disclosures already made keep the PDF they were made from.
Lenders using the template get the new PDF from the next night's run.

## How to check or download a template

The list shows what each template is **Used for**, its **Description**, **File**, **Version**, how many **Fields** it has, which
lenders it's **Used by**, and whether it's **Active**. Click **Download** to save a copy of the PDF.

## How to switch a template off or on

1. Click **Switch off** next to the template. You see *"... switched off. Lenders using it get no bills or
   disclosures until they have an active template."*
2. To use it again, click **Switch on**.

## Field names

These are the monthly bill's fields. The five **required** fields are marked ✔. Fields ending `.Page2` are the same value printed on the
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
| Summary | `Bill.Summary.AmountPastDue`, `.CurrentDue`, `.LateFees` | The bill's totals. `.LateFees` is **every fee owed**: late fees plus returned payment and skip tracing fees |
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

## Repayment disclosure field names

The repayment disclosure (the *Loan Conversion to Repay* letter) has **two pages**: page 1 is the disclosure
itself, page 2 lists the loans. Its field names start `TILA.`. Required fields are marked ✔. See the
**Repayment Disclosures** guide for how each figure is worked out.

| Group | Field name | What it prints |
|-------|-----------|----------------|
| Page 1 | `TILA.Borrower.Name` ✔, `TILA.Borrower.Id`, `TILA.Borrower.Address` ✔ | Borrower's name, account number and role (e.g. 0000012345-B), address |
| Page 1 | `TILA.Creditor.Name`, `TILA.Creditor.Address` | Lender's name and address |
| Page 1 | `TILA.TotalLoanAmount`, `TILA.AmountFinanced` ✔ | Everything owed: principal + unpaid interest + late fees |
| Page 1 | `TILA.Itemization.AmountPaidToBorrower`, `TILA.Itemization.InitialFinanceCharges` | The principal, and the unpaid interest + late fees |
| Page 1 | `TILA.InterestRate` | The rate, or "Varies – see page 2" when the loans' rates differ |
| Page 1 | `TILA.FinanceCharge` ✔, `TILA.TotalOfPayments` ✔, `TILA.APR` ✔ | Interest the payments will charge, all the payments, the APR |
| Page 1 | `TILA.Rate.Type`, `TILA.Rate.Description` | Fixed / Variable, and a sentence about the rate (and any ACH discount) |
| Page 1 | `TILA.Fees.Description` | The program's late fee |
| Schedule | `TILA.Repayment.Row1.NumberOfPayments` ✔, `….AmountOfPayment` ✔, `….BeginningOn` ✔ … `Row6` | e.g. 119 payments of $150.00 beginning 12/01/2026 |
| Schedule | `TILA.Repayment.PaymentPeriod`, `.LoanTerm`, `.FirstPaymentDate` | "Monthly, due on the 1st of each month", "120 months", the first payment date |
| Schedule | `TILA.Repayment.AdditionalTerms` | The program's **Additional repayment terms** |
| Page 2 | `TILA.Borrower.Name.Page2`, `TILA.Borrower.Id.Page2`, `TILA.Borrower.Address.Page2`, `TILA.DisclosureDate.Page2` | Same as page 1, and the date it was made |
| Loan rows | `TILA.Loans.Loan1.LoanNumber` ✔ … `Loan8`, with `.LoanType`, `.InterestRate`, `.Balance`, `.PastDue`, `.TotalDue` | Each loan: number, program name, rate, principal balance, past due, total due |
| Page 2 | `TILA.Loans.TotalBalance`, `.TotalPastDue`, `.TotalAmountDue`, `.PaymentDueDate` | All the loans' totals and the next payment due date |
| Page 2 | `TILA.Loans.AdditionalInformation` | The program's **Additional loan information / notices** |
| Page 2 | `TILA.Creditor.Phone`, `TILA.Creditor.Website`, `TILA.DocumentId` | Lender's borrower call center phone and website; the disclosure's number, e.g. RD-00000042 |

A disclosure with 9 to 16 loans prints both pages with loans 1–8, then page 2 again with loans 9–16.

## Good to know

- **Refused uploads:** *"The PDF has fields a bill (or the disclosure) doesn't fill (check the spelling): ..."* lists the wrong
  names. *"The PDF needs these fields: ..."* lists missing required ones. Fix the PDF in Acrobat and upload it
  again.
- **More than 8 loans.** A bill with 9 to 16 loans prints the bill page twice (loans 1–8, then 9–16), then the
  information page. That needs the page-number fields. Without them the page warns *"Without the page-number
  fields (Bill.Statement.PageNumber and Bill.Statement.PageNumber.Page2), bills with more than 8 loans can't
  be made."* Bills with up to 8 loans still work.
- **Switched-off templates stop bills.** A lender whose template is switched off gets no bills until it has
  an active one. Bills that are due are made on a later night once it's fixed, as long as the due date hasn't
  passed.
- A template code that's already used for something else (a bill, a disclosure, an email) can't be reused:
  *"Template ... is already used for something else. Pick another code."*
- Long values are shrunk to fit their box; addresses and messages wrap onto several lines.

## Late letters

A **late letter** is the PDF form that a loan program's late schedule prints when a loan is a number of days late. On the
**Loan Programs** page, **Late schedule** tab, a **Send letter** step picks one of these as its **Template**.

1. Make the PDF as for a bill, naming each box with one of the **late letter field names** below. A PDF with any other
   field name is refused. It must have **AccountNumber**, **LoanNumber** and **RoleCode**, so the letter can be matched
   to the person and loan.
2. Under **Upload a template**, choose **Used for: Late letter**, then type a code and upload as for any template.

Each night, for every loan that reaches the step, Pegasus makes **one letter for the borrower and one for the cosigner**,
each with that person's own account number and role code (B or C). A person with no mailing address, or whose address is marked
returned mail, gets no letter, and the reason is recorded. The letters are written to the print folder for staff to print and mail.

**Late letter field names:** AccountNumber, LoanNumber, RoleCode, SourceAccountNumber, FirstName, MiddleInitial, LastName,
AddressLine1, AddressLine2, AddressLine3, City, StateProvince, PostalCode, Country, LenderName, BorrowerCallCenterPhone,
NextPaymentDueDate, ScheduledPayment, AmountPastDue, DaysPastDue, LateFeeAmount, OtherFeesAmount, PrincipalBalance, InterestAccrued, TodayDate.

Late emails are written on the **Email Templates** page, not here.
