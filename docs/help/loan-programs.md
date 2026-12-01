# Loan Programs

A loan program (loan type) sets the terms its loans share: which lender owns it, its interest rate, minimum
payment, late fee, when ACH debits and bills happen, and whether its loans are reported to the credit bureaus.
Each program also has a **late schedule** that says what happens when a loan is a given number of days late.

![The Loan Programs page with a program open on the Details tab](images/loan-programs.png)

## Before you start

- You need to see at least one **Loan Program** field to open the page. Fields set to **N** are hidden, fields
  set to **I** are shown but locked, and fields set to **U** can be changed.
- To add a program you need **Loan Program › Add new records**; to delete one, **Loan Program › Delete
  records**. Late schedule steps have their own permissions under **Loan Program Delinquency Step**.
- The lender must already be set up on the **Lenders** page. For a variable-rate program, the rate schedule
  must already be set up on the **Variable Rates** page.

## How to find a program

1. In the left menu, open **Controls** and click **Loan Programs**.
2. Under **Find a program**, type part of the **Loan type code or name** and click **Search**.
3. Click the loan type in the list to open it.

The **Rate** column shows the rate with its type, for example *"Fixed 5.125%"* or *"Variable 5.125%"* (today's
rate from the schedule). *"Variable, no rate today"* means the schedule has no rate covering today.

## How to add a program

1. Click **New program**.
2. Type the **Loan type code** and **Name**, and choose the **Lender**. Neither the code nor the lender can be
   changed once the program is added.
3. Under **Interest rate**, choose the **Rate type**:
   - **Fixed**: type the **Fixed rate (% a year)**, for example 5.125.
   - **Variable**: choose the **Rate schedule**. The hint below it shows the rate a loan loaded today would
     start at.
   Tick **Zero rate allowed** only if the program may have a 0% rate.
4. Under **Repayment**, fill in **Minimum payment ($)**, **Maximum term (months)**, **Days to first payment**
   (after the interest start date), **ACH debit days before due**, **Bill days before due** and **On-time
   payment (%)**.
5. Under **Late fee**, choose the **Late fee type** and fill in the amount (see below).
6. Under **Credit reporting**, tick **Report these loans to the credit bureaus** if they should be reported,
   and choose the **Metro 2 portfolio type** and **Metro 2 account type** (for example 12 = education loan).
7. Click **Add program**. You see *"Program added. Now set up its late schedule."*

## How to change a program

1. Open the program, make your changes on the **Details** tab and click **Save**. You see *"Program saved."*
2. To throw away changes you haven't saved, click **Undo changes**.

Each loan copies the program's rate when it's loaded and keeps it. **Changing the rate here affects new loans
only.** For a variable-rate program, each loan copies the **rate schedule**: choosing another schedule here affects
new loans only, but rate changes made on the **Variable Rates** page reach every loan on that schedule. The
**History** tab shows who changed what, and when.

## How to set forgiveness and the academic period

On the **Details** tab, under **Forgiveness and academic period**:

1. **How loans are forgiven**: a program forgives its loans one way: **no forgiveness**, **a fixed dollar amount**, **a percentage of the
   original amount**, or a **service obligation** (the borrower owes service such as teaching or medical service; staff will enter the months served by hand, which isn't built yet). A fixed amount can be from $0.01 up to the loan's current balance; a percentage is of
   the original principal amount, never of the current balance.
2. Choose the **Forgiveness payment code**: the code a forgiveness is posted with. It must be a code marked **Forgiveness** on **Payment Codes**. It is needed as soon as the program forgives (not "No forgiveness"), and a forgiveness batch can't be saved without it.
3. Tick **Loans need an academic period** if every loan of the program must have the month and year its grant or scholarship starts and
   ends. When it is off, the period is optional and the loan load doesn't require it.
4. **What a stop refunds**, **Refund collection costs and fees too** and **A stop pauses the term** are for a program with a service
   obligation. They aren't used yet.
5. Click **Save**.

Forgiving a loan is done with a payment code that has **Forgiveness** ticked (see **Payment Codes**).

## How to set the late fee

1. Choose the **Late fee type**:
   - **No late fee**: nothing else to fill in.
   - **Fixed dollar amount**: type the **Late fee ($)**, for example 15.
   - **Percent of the scheduled payment**: type the **Late fee (% of scheduled payment)**, for example 5.
2. Optionally type a **Minimum fee ($)** and **Maximum fee ($)**. The fee is never less than the minimum or
   more than the maximum. These are mainly useful for a percent fee.
3. Optionally type a **Lifetime maximum on a loan ($)**: the most late fees one loan can ever be charged. When a new fee
   would go over it, the fee is cut to what is left, and no more are charged. Fees that staff waive don't count.
4. Type a **Minimum past due amount ($)** if small amounts should be ignored. Late emails, calls, letters and fees start
   only when **more** than this is past due. **0** means any amount.
5. Click **Save**.

**When a late fee is charged.** Each night the delinquency job charges **one fee for each missed payment**, once
that payment is as many days late as the late schedule's **Charge late fee** step (for example 30). A payment is never
charged twice. For a percent fee, the oldest missed payment's fee is worked out on the scheduled payment less any partial
payment the borrower made; each later missed payment is worked out on the full scheduled payment. No fee is charged while
the borrower has an open identity theft claim covering the loan.

## How to set the returned payment and skip tracing fees

These two fees are **off** for every program until you turn them on, because Compliance hasn't yet said whether they may be charged. Each is separate from the late fee: it has its own balance and does **not** count toward the late fee's lifetime maximum.

1. Under **Returned payment and skip tracing fees**, tick **Charge a returned payment fee** and/or **Charge a skip tracing fee**.
2. Type the amount in dollars, for example 25. It is a fixed amount.
3. Optionally type a **maximum**. The fee is never more than it, and the maximum can't be less than the fee.
5. Click **Save**.

Unticking a box stops that fee being charged for the program. Fees already charged stay on the loans.


## How to set up the late schedule

1. Open the program (it must be saved first) and click the **Late schedule** tab.
2. Click **Add a step**. A new row appears.
3. Type the **Days late** and choose the **Action**: **Send email**, **Staff call**, **Send letter** or
   **Charge late fee**.
4. For **Send email** or **Send letter**, choose the **Template**. A step without one shows **Needs a
   template**. A **Send email** step needs an email written on the **Email Templates** page; a **Send letter** step needs a
   **Late letter** uploaded on the **Bill and Letter Templates** page (not a repayment disclosure).
5. Tick **Active**, then click **Add** on that row. You see, for example, *"Step added: send email at 10 days
   late."*

Each row is saved on its own: change a row and click **Save** on that row, or click **Delete** to remove it.
Click **Cancel** to drop a row you haven't added yet.

**What happens each night.** For every loan that is late (more than the **Minimum past due amount** is owed), a step fires
once, when the loan has been that many days late. **Send email** and **Send letter** steps go to the borrower and the cosigner,
each with their own account number and role code. A person with no email address or mailing address (or one marked returned mail)
is skipped, with the reason recorded. A failed one is tried once more the next night. A **Staff call** step waits for staff.
If a payment brings the loan back below a step's days late, that step can fire again if the loan falls behind again. Nothing is
sent while a borrower has an open identity theft claim covering the loan.

## How to set up deferment

Under **Deferment** on the **Details** tab:

1. Tick the types this program allows under **Deferment types this program allows** and click **Save allowed types**. The types come from the
   **Deferment Types** page (see its guide).
2. Choose **New loans start in**: one of the allowed types, or **None (straight into repayment)**, then click **Save**.
3. If loans can arrive without a repayment date, type **Default deferment (months)**: repayment then starts that many months after loading.
4. Choose **Repayment notice email** if borrowers should be emailed when their repayment terms are made, a number of days before the deferment ends (the
   days are set on the deferment type). The email goes out with the repayment disclosure. Pick an email template from the **Email Templates** page, or
   **None (no email)**.

Only loans loaded after you save start deferred. A deferred loan has no payment terms and no payment is due until repayment starts.

## How to delete a program

1. Open the program and click **Delete**, then **Yes, delete**. Its late schedule is deleted with it.

You can't delete a program that loans use: *"Loans use this program, so it can't be deleted."*

## Good to know

- **On-time payment (%)** is the share of the scheduled payment that counts as paying a month. At 90, a
  payment of at least 90% of the scheduled payment moves the due date forward. It must be more than 0 and at
  most 100.
- **ACH debit days before due**: 0 means ACH borrowers are debited on the due date; otherwise this many days
  before it, at most 15.
- **Bill days before due**: how many days before each due date the monthly bill is made, from 1 to 25
  (usually 21).
- **Repayment disclosure template** (under **Repayment disclosure**) is the PDF this program's repayment
  disclosures are filled from. It must already be uploaded on the **Bill and Letter Templates** page. Programs of
  one lender can use different templates when their disclosure wording differs. A program gets **no disclosures**
  until one is chosen, and loans from programs with different templates never share a disclosure.
- **Additional repayment terms** and **Additional loan information / notices** (under **Repayment disclosure**)
  print on the repayment disclosure, in the boxes of the same names. Leave them blank to print nothing. When a
  disclosure covers loans of several programs, each program's text is printed once.
- Loans in the same billing group must have programs with the same ACH debit days and bill days, so changing
  these can affect which loans can be grouped.
- A 0% fixed rate needs **Zero rate allowed** ticked.
- A program that reports to the credit bureaus needs a Metro 2 portfolio type and account type, and its
  lender's **Metro 2** tab must be filled in. If it isn't, you see *"Lender ... isn't set up for credit
  reporting yet. On the Lenders page, fill in: ..."*
- Only one step of each action per days-late value: *"There's already a EMAIL step at 10 days late."*
- If a save is refused for several reasons, the page shows *"Not saved. Please fix the following:"* and a list.
