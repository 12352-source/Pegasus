# Loan Entry

The Loan Entry page keys in new loans by hand, as if the agency had sent them in its loan file. Each loan gets
exactly the same checks as a loan sent by the agency. People already on file are matched by SSN, and the loan is
recorded as keyed in by you.

![The Loan Entry page with the One loan form](images/loan-entry.png)

## Before you start

- You need **Loan Load Batch › Add new records**. Without it the page isn't in the menu.
- At least one agency must be set up to send loans. If none is, the page says there are no active API keys; ask
  a developer to add one.
- Have the loan's paperwork to hand: source loan ID, lender, program, dates, amounts, and the borrower's details
  (an SSN is required for the borrower and any cosigner).

## How to key in one loan

1. In the left menu, open **Servicing** and click **Loan Entry**.
2. Pick the **Agency (loan source)**. The loan is recorded as sent by this agency.
3. Optionally type a **Batch label** for the batch log. If you leave it blank, Pegasus makes one up.
4. On the **One loan** tab, under **Loan**, fill in **Source loan ID** (the loan's ID at the agency), and
   optionally **Source account number**.
5. Pick the **Lender**, then the **Loan program** (only that lender's programs are listed).
6. Fill in **Loan open date**, **Interest start date**, **Original principal ($)** and **Principal balance ($)**.
   Pick the month and year of **Academic period starts** and **Academic period ends** for the grant or scholarship. They are marked
   as needed only when the program asks for them.
7. Optionally fill in **Monthly payment ($)** and **Number of payments**. Leave them blank to have them worked out.
8. Under **Borrower**, fill in the name, **SSN** and the other details. Add one address and one phone.
9. To add a cosigner, click **Add a cosigner**. To add references, click **Add a reference** (up to 3).
10. Click **Load this loan**.

When it works you see **Loan … loaded, borrower account …**, and the form is cleared.

## How to load a batch from a file

1. Pick the **Agency (loan source)** and, optionally, type a **Batch label**.
2. Click the **Paste JSON** tab.
3. Paste the batch, in the same format the agency's loan file uses, into **Batch JSON**. Up to 500 loans.
4. Click **Load this batch**.

If every loan loads, the box is cleared. Click **Clear** to empty it yourself. A batch label you type replaces the
label in the file.

## How to read the result

A **Result of batch** box shows how many loans were received, loaded, already on file and rejected. Each loan has
a line with its **Source loan ID**, **Result**, **Loan number**, **Borrower account** and **Problems and notes**:

- **Loaded**: the loan was added.
- **Already on file**: this agency already sent a loan with this source loan ID. Nothing changed; its loan number
  is shown.
- **Rejected**: nothing was added. The problems say which box is wrong, for example *Borrower › SSN: must be 9
  digits, with no dashes or spaces*.

Lines starting with **Note:** are not errors; the loan was still loaded. The **Terms** line shows the payment, the
number of payments and the first due date the loan got.

## Good to know

- The rate, due date and billing come from the loan program, not from this form.
- If you leave the payment blank, or the payment you type doesn't pay off the loan, Pegasus sets a payment that
  does, and a **Note:** says so. If you leave the number of payments blank, the program's maximum is used.
- The payment can't be less than the program's minimum, and the number of payments can't be more than its maximum.
  The hints under those boxes show both once you've picked a program.
- **A person already on file is kept as they are.** The name, address and phone you type for them are not used.
  Update them on the **People** page if they've changed.
- **The SSN must belong to the same person.** If the SSN is already on file, the first and last name you type, or
  the date of birth, must match that person. If neither does, the loan is rejected: *SSN: doesn't match the person
  on file with this SSN…*. Check the SSN against the paperwork. Capitals, spaces, hyphens and apostrophes in the
  name don't matter.
- A reference without an SSN is always added as a new person.
- The same person can't be on one loan twice, for example as borrower and reference.
- SSN and driver license boxes hide what you type. The hint under them shows only the last 4 and how many digits
  you've typed, so you can check without the full number on screen.
- You can type a phone number as 512-555-0100; Pegasus turns it into +15125550100. Use **+** and the country code
  for a number outside the US.
- Each person gets only one address and one phone here. Add more on the **People** page.
- To start over, click **Clear the form**.
- Find loaded loans on the **Loans** page by loan number.
