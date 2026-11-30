# Loans

The Loans page shows everything about one loan: where it came from, its status and rate, its balances, the people
on it, its payment terms, ACH, payments, notes and daily interest. Each loan has its own **loan number**.

![The Loans page with a loan open on the Details tab](images/loans.png)

## Before you start

- You need to see at least one Loans field for the page to be in the menu. Boxes you can only view are greyed out,
  and fields you have no access to are hidden.
- To sign a loan up for ACH, change its bank details or take it off ACH, you need **U** on the loan's payment
  method, routing number and account number.
- Loans are not added on this page. They come from the agency's loan file or the **Loan Entry** page.

## How to find a loan

1. In the left menu, open **Servicing** and click **Loans**.
2. Under **Find a loan**, fill in one or more of **Loan number**, **Source loan ID**, **Borrower account**,
   **Borrower name** (the start of the first or last name) and **Status**.
3. Click **Search**, then click the loan number in the results.

The **Details** tab shows the loan's **Academic period starts** and **Academic period ends** (the month and year its grant or
scholarship covers), when the loan has them. They come from the loan load or Loan Entry.

If only one loan matches, it opens straight away. The results show the borrower, program, status and, if you can
see them, the principal and days late. While a loan is open beside the list, the program is left out so the
list fits.

## How to change a loan's status, dates or rate

1. Open the loan. The **Details** tab shows where it came from (source agency, source loan ID, source account
   number), its lender and program. These can't be changed.
2. Under **Status**, change **Status**, **Opened**, **Closed** or **Interest starts** as needed.
3. Under **Interest rate**, change **Rate type** or **Current rate (% a year)**. A **Variable** loan also needs a
   **Rate schedule**.
4. Click **Save**. You see **Loan saved.** To start again instead, click **Undo changes**.

The rate was copied from the loan program when the loan was loaded. Changing it here changes only this loan.

## How to sign a loan up for ACH

1. Open the loan and click the **ACH** tab. It says whether the loan pays by ACH or is on paper billing, and how
   much the ACH discount takes off the rate.
2. Under **Sign up for ACH**, type the **Routing number** and **Account number**, and choose the **Account type**: **Checking** or **Savings**. The ACH file needs it, because a savings account is debited with a different code. It starts as Checking, so change it when the borrower says the account is a savings account.
3. Click **Sign up for ACH**. You see **Signed up for ACH. The ACH discount has been taken off the rate.**

To change the bank details of a loan already on ACH, type the new numbers under **Change bank details** and click
**Save bank details**.

## How to take a loan off ACH

1. On the **ACH** tab, click **Take off ACH**.
2. Click **Yes, take off ACH** (or **No** to keep it).

The loan goes back to paper billing, its bank details are removed and the ACH discount is added back to its rate.

## How to ask for a repayment disclosure

1. Open the loan and click the **Payment terms** tab.
2. Under **Repayment disclosure**, click **Ask for a repayment disclosure**. You see *"Asked for. Tonight's
   letter run makes the disclosure and puts it in the print folder."*

For a loan in a billing group, the disclosure covers the whole group. You need **Repayment Disclosure › Add new
records**; the button only shows for an active loan. Asking twice before the run is refused: *"A repayment
disclosure has already been asked for on this loan. Tonight's run makes it."* You don't need to ask after
changing terms: saving terms sends one by itself.

## How to waive a late fee

A late fee is charged for each missed payment. Staff given **Loan Late Fee Waiver › Add new records** can waive some or all of one.

1. Open the loan and click its **Delinquency** tab. Under **Late fees** each missed payment has its own row, with its **Fee** and
   how much is already **Waived**.
2. In that row, under **Waive**, type the **amount** (up to what is left of that fee) and the **reason**, then click **Waive**.
3. You see, for example, *"Waived $2.00 of the late fee for the payment due 2026-03-01."* The loan now owes that much less in
   late fees, and **Late fees owed now** above the list drops.

Good to know:
- The reason is required and is kept with the waiver, with who waived it and when.
- You can't waive more than is left of the fee, or more than the loan owes in late fees today. A fee the borrower has already paid
  can't be waived.
- A waived fee is **never charged again** for that missed payment. It also frees room under the program's **Lifetime maximum on a
  loan**, so a later missed payment can be charged up to it.
- To take a waiver back, type the reason in the box beside it and click **Undo**. You need **Loan Late Fee Waiver › Is Reversed** set
  to **U**. The fee is owed again. A waiver can be undone once.
- Waivers appear in the **Financial updates** report and on the loan's **Balances** tab as **Late fees waived**.

## How to charge a skip tracing fee

A skip tracing fee is for the work of finding a borrower the lender can't reach (mail comes back, the phone is disconnected, nobody answers emails). Staff given **Loan Fee › Add new records** can charge it, and only if the loan's program has the fee turned on (Loan Programs page).

1. Open the loan and click its **Delinquency** tab. Under **Returned payment and skip tracing fees**, type what you found in the box, for example *"Mail returned from both addresses"*. A note is required.
2. Click **Charge skip tracing fee**. The button shows the amount.
3. The fee appears in the list below and on the loan's **Timeline**, and **Skip tracing fees owed** on the **Balances** tab goes up.

- The fee can be charged again for a later effort, each time with its own note.
- **It can't be charged** when the borrower is under an SCRA benefit, when the borrower has an open identity theft claim covering the loan, or when the loan is paid off. The panel says which.
- Returned payment fees appear in the same list. They are charged when a payment is reversed as **Returned** (see the Payments guide); the ACH return file that will charge them automatically comes later.

## How to waive a returned payment or skip tracing fee

Staff given **Loan Fee › Waived Amount** set to Update can waive some or all of a fee, and staff given **Loan Fee Waiver › Is Reversed** set to **U** can take a waiver back.

1. In the same list, type the amount and the reason in the fee's row and click **Waive**.
2. You can't waive more than is left of that fee. A waived amount is never charged again unless you undo that waiver.
3. Each waiver is listed under its fee. To take one back, type the reason in the box beside it and click **Undo**. The fee is owed again and the loan owes that much more. A waiver can be undone once, and the fee can then be waived again.

## How to record an SCRA benefit

When a servicemember **asks** for the protection of the Servicemembers Civil Relief Act (written notice and a copy of their orders), record it
on the loan. A DMDC check on the SCRA Checks page doesn't start it by itself. You need **Loan Scra Benefit › Add new records**.

1. Open the loan and click its **Delinquency** tab. Under **SCRA benefit**, fill in **Starts** (when active duty began), **Ends** if you know
   it (leave it empty while it is still in effect), **Request arrived** (the day the written request came in) and an optional **Note**, such as
   *Orders received, copy kept*.
2. Click **Record benefit**. You see *"The SCRA benefit was recorded."*

What it does:
- **No late fee** is charged for any missed payment **due during the benefit** (from **Starts** through **Ends**). A payment missed before
  it started is still charged. Late emails, letters and calls carry on, and payments and ACH are unchanged.
- **Fees already charged.** If late fees were already charged for payments due in that period, a note tells you how many and how much, and
  the **Late fees** list marks each *Due during an SCRA benefit*. Nothing is waived for you: waive any that shouldn't stand (see **How to
  waive a late fee**).
- The 6% interest cap isn't handled yet.

Good to know:
- Only the **borrower** qualifies, and only for service that began **after the loan was opened**. A start date on or before the loan's opened
  date is refused.
- A loan can't have two benefits that overlap. A start date can't be in the future.
- To end a benefit, pick the **end date** in its row and click **End it** (needs **End Date** set to **U**).
- If a benefit was entered by mistake, type the reason in its row and click **Cancel it** (needs **Is Cancelled** and **Cancel Reason** set to
  **U**). A cancelled benefit counts for nothing. Benefits are never deleted.

## How to defer a loan

A deferment is a period with no payment due. Staff given **Loan Deferment › Add new records** can defer a loan that is in repayment (including one that is behind, see below). The loan's program must allow
the type (see the **Deferment Types** guide), and a type marked *needs special permission* (forbearance, for example) also needs **Loan Deferment › Is Restricted Type**
set to **U**.

1. Open the loan and click its **Deferment** tab.
2. Under **Defer this loan**, choose the **Type**, enter the **Last day of the deferment** (repayment starts the next day) and, if you like, a **Note**.
3. Click **Defer the loan**. You see *"The loan is deferred. Repayment starts …"*

What happens:
- The loan's status becomes **DEFERRED**. No payment is due, and it gets no bills, late fees, emails, letters or calls. Interest keeps adding up and is never added to the
  principal. Payments are still accepted and pay interest first; they don't end the deferment.
- Its payment terms are kept as history, with only the payments already due left on them. The program's maximum number of payments counts those, so the new terms
  made when repayment resumes use what is left.
- The nightly run makes the new terms the number of days before the end that the type says, sends the repayment disclosure (and the program's notice email, if it has one),
  and starts repayment the day after the last day. See the **Deferred Loans Report** guide.

Good to know:
- A loan whose first payment hasn't fallen due yet can't be deferred.
- **A loan that is behind (past due):** you can defer it, whatever the type, if you have **Loan Deferment › Is Granted While Past Due** set to **U**; without it the loan is refused.
  Deferring clears the missed installments, so the loan is **not behind or delinquent** when repayment starts. A payment that came due and was missed still counts toward the
  program's maximum number of payments. A note on the form tells you the loan is behind.
- **Late fees:** if the loan owes late fees, the form shows **Waive the late fees already charged** with the amount. It is **unticked**, so the fees stay owed. Tick it to waive them
  all (you also need **Loan Late Fee Waiver › Add new records** set to **U**, the same permission as the Late Fees tab). The waiver appears there with the reason *Deferment … granted*.
- **Back-dating:** with **Loan Deferment › Is Back Dated** set to **U** you also see **First day of the deferment**. Leave it empty for today, or pick an earlier day (not before the loan
  opened or the day after a previous deferment ended). Installments that would have come due from that day on are treated as never due, and only payments due before it count toward the
  program's maximum.
- **Bills and ACH:** bills made for the deferred months are **cancelled** automatically (the message tells you how many). A bill that also carries other loans is left: ask billing staff to
  re-make it. If the borrower is on ACH it **stays on file but isn't debited** while the loan is deferred; it carries on when repayment starts. The partial-payment amount starts at $0.00 again.
- To change when repayment starts, in the deferment's row pick the **new last day**, type the **reason** and click **Move or end it** (needs **Loan Deferment › Expected End
  Date** set to **U**). Terms already made for the old date are removed (needs **Payment Term › Delete records**) and made again for the new date, with a new disclosure.
- **If you deferred the wrong loan, or made a mistake:** in the deferment's row type the **reason** and click **Undo this deferment** (needs **Loan Deferment › Status** set to
  **U**). The loan goes back to repayment exactly as it was: its status, due date and payment terms. Terms already made for the deferment are removed (needs **Payment
  Term › Delete records**). The deferment stays in the list, marked **CANCELLED**, with your reason. You can't undo once repayment has started, or when the due date it
  would go back to has already passed (the loan would then be late): move or end the deferment instead. A loan that was **loaded** deferred can't be undone either, since it was never in repayment.
- Loans from some programs start deferred when they are loaded; they appear here too.

## How to see the rest of a loan

- **Balances:** original amount, principal, unpaid interest, late fees charged, paid and waived, last paid date, next payment due, due day (a **deferred** loan shows *none: deferred* and the **Repayment starts** date instead; see the **Deferment Types** guide),
  **Paid toward next month**, days and amount past due, and the scheduled payment. View only.
- **People:** the borrower, cosigner and references, with their roles and account numbers. Click a name to open
  the person on the People page. An identity theft claim shows next to the name.
- **Payment terms:** the loan's monthly schedule. See the **Payment Terms** guide. While this tab is open the loan uses
  the full width of the page (the search box moves above it), so every row's **Check** and **Add** buttons fit. Under it, **This loan's
  repayment disclosures** opens the Repayment Disclosures page, and **Ask for a repayment disclosure** asks for
  one (see below).
- **Payments:** the 10 most recent payments. Click **All payments, posting and reversals** to open the Payments page,
  or **This loan's monthly bills** to see its bills.
- **Notes:** notes about this loan, newest first. They're added on the person's **Notes** tab on the People page.
- **Delinquency:** what the late schedule has done for this loan: emails sent, letters made and staff calls, and how each turned out (a call's outcome is recorded on the **Call Queue** page), the loan's **SCRA benefit** (see **How to record an SCRA benefit**) and its **late fees**, where staff can waive them (see **How to waive a late fee**). You need to see the **Delinquency Action** fields.
- **Deferment:** the loan's deferments and, if you have the permissions, deferring it or moving the end (see **How to defer a loan**).
- **Interest:** how each day's interest was worked out (balance × annual rate ÷ days in the year), for the latest
  120 days.
- **Timeline:** what has happened to the loan, newest first: when it was loaded, the repayment terms (click **Details** to see the payment, number of payments, first and last due
  dates, APR and totals), terms changed, deferments, ACH on and off, status changes, late fees charged and waived, disclosures sent, and when the loan first went delinquent and
  when it caught up. Anyone who can see the loan can see its Timeline. Events are never changed or removed. A loan loaded before the Timeline existed shows earlier events that were
  **built later** from its history (each one says so in its Details), so some early ones may be missing. The History tab is different: it lists who changed which field.
- **History:** changes to the loan, its people and its payment terms.

## Good to know

- Balances and due dates can't be changed by hand. They change through payments, reversals and the nightly jobs.
- **Paid toward next month** is money already applied to the loan that isn't yet enough to move the due date.
  Nothing is held back.
- **Interest rate must be from 0 to less than 100%.** The rate is a percentage, so 5.25 means 5.25%. Some programs
  don't allow 0%.
- **A variable-rate loan needs a rate schedule.** Pick one under **Rate schedule**. A fixed-rate loan has none.
- **Routing number isn't a valid 9-digit ABA routing number.** Check the number on the borrower's check or bank
  letter. The account number must be 4 to 17 digits.
- The ACH account number is masked. Click **Reveal** to see it; this is recorded in the history.
- Every loan is in a **billing group**, and the **ACH** tab says which. If the group has **other loans**, the loan's
  payment method and bank details follow the group, so change them on the **Billing Groups** page, or move the loan
  to a group of its own first. A loan **alone** in its group changes its own here, and the group follows.
- A loan moves between billing groups on the **Billing Groups** page, not here.
