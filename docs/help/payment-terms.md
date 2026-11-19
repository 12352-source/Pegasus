# Payment Terms

A loan's payment terms set how much the borrower pays each month and for how many months. The terms are steps of
one monthly schedule: a new term takes over from an older one. Pegasus checks that the terms pay off the loan
before it lets you save them. The same terms are on the Loans page's **Payment terms** tab.

![The Payment Terms page with a loan's terms and a reduced payment plan checked](images/payment-terms.png)

## Before you start

- You need to see at least one payment term field for the page to be in the menu.
- To add a term you need **Payment Term › Add new records**. To change a term you need **U** on its fields.
- Know the loan number, and the new payment amount, number of payments and first due date.
- A **deferred** loan has no current terms. Its **pending** terms (made by the nightly run ahead of repayment, or by you) are the ones first due after the deferment began; you can add or change them, and every change makes a new repayment disclosure. Reduced-payment plans are not available while a loan is deferred. See the **Deferred Loans Report** guide.

## How to see a loan's terms

1. In the left menu, open **Servicing** and click **Payment Terms**.
2. Type the **Loan number** and click **Show terms**.

Each term shows its **Status**, **Expected payment ($)**, number of **Payments**, **Effective** date, **First due**
date and **Disclosure**. The note above the table shows the program's minimum payment, its most payments for the
life of the loan, and the loan's next due date.

## How to add a payment term

1. Click **Add a payment term**. A **New** row appears at the top, filled in from the latest term and starting on
   the loan's next due date. **Effective** is today, or that next due date if it has already passed (the loan
   is behind), so the new term still covers the missed payment and the loan stays late until it's paid.
2. Change **Expected payment ($)**, **Payments** (the number of monthly payments), **Effective** and **First due**.
3. Click **Check** to run the payoff check without saving. Read the result.
4. If the check is fine, click **Add**. You see **Payment terms saved. A repayment disclosure will be sent with the
   nightly letters.**

To throw the new row away, click **Cancel**.

## How to plan reduced payments

Use this when a borrower asks to pay less for a while. For example, a loan is $100 for 120 payments, and in
November the borrower asks for $75 for 12 payments from 2027-01-01, then $90 for 12 payments from 2028-01-01.
Pegasus adds the last step, the rest of the payments, for you.

1. Click **Plan reduced payments**. You need **Payment Term › Add new records**.
2. Fill in the first step: the **Payment ($)**, the number of **Payments**, and **First due**, the date of its first
   payment. A step must pay at least one month of interest (the loan's principal × the yearly rate ÷ 12). To go
   **below the program's minimum** you need **Payment Term › Is Reduced Payment** set to **U**; ask an administrator.
   Every plan is recorded in the loan's history.
3. Click **Add a step** for each further reduced step. Each step must start in a later month than the one before.
4. Click **Check plan**. A **Then** row shows the rest that Pegasus worked out: its payment, how many payments, and
   when it starts. Read the payoff check under the table.
5. If it's fine, click **Save plan**. You see **Reduced payment plan saved. A repayment disclosure will be sent with
   the nightly letters.** Every step and the rest are saved together, and one repayment disclosure is sent.

Click **Remove** to take a step out, or **Cancel** to close the plan without saving.

**How the rest is worked out.** The program has a most payments for the whole life of the loan. Pegasus counts
every payment in the steps before the rest, the ones already due and the ones planned, and the rest gets the
maximum **minus that count**. In the example, 12 payments in 2026 + 12 + 12 = 36, so with a maximum of 120 the rest
is 84 payments, starting 2029-01-01. The payment is the lowest level amount that pays the loan off; the last
payment may be smaller. If that amount would be under the program's minimum, the minimum is used for as many
payments as it takes. If the steps already pay the loan off, there is no rest.

A saved step shows **Reduced** in its **Status**.

## How to change a term

1. Edit the boxes in the term's row.
2. Click **Check** to see the result, then **Save**.

A **Replaced** term is kept only for the record: its boxes are locked and it has no buttons.

## How to read the payoff check

After **Check**, a **Payoff check** box shows, starting from the next due date: how many payments are left, the
last payment and its date, the total of payments, the finance charge and the APR. It assumes each payment is made
on its due date, no new late fees, and today's rate (including any ACH discount).

## Good to know

- **Status** shows **Current** for the term the loan's next due date falls in, **Replaced** for a term a newer one
  has replaced, and **New** for a term not saved yet. The current term is set by Pegasus, not by you.
- A term runs from its first due date until the month before the next term starts. A newer term replaces older
  ones that start in its month or later.
- **First due** must be on day 1 to 28 of the month, and can't be before **Effective**.
- The expected payment can't be less than the program's minimum, unless it's a step of a reduced payment plan made by someone granted **Is Reduced Payment**. There
  can be no more than 2 months between payments.
- Saving terms can move the loan's next due date and due day to fit the new schedule.
- **These terms don't pay off the loan: … would still be owed after the last payment on ….** The message goes on
  to say what would pay it off, for example a higher payment or more payments. Change the term and check again.
- **These terms pay off the loan early: …** is a note, not an error. You can still save.
- **The schedule has … payments in all, … of them already due …, more than the program's maximum of … for the life
  of the loan.** The maximum counts every payment on the loan, not only the ones still to come. Use fewer payments
  with a higher amount.
- **A newer term starting … replaces this one, so it would never be used. Change the newer term instead.**
- A loan in a **billing group with other loans** must keep the group's due day. Terms that would move it are
  refused, with a note to move it to a group of its own first (Billing Groups page). A loan alone in its group can
  move its own due day, and the group follows.
- The **Disclosure** column shows the term's APR and whether its repayment disclosure is **to be sent** or **sent**.
  The nightly letter run sends it; for a loan in a billing group the disclosure covers the whole group. The
  letter's figures are worked out again on the night it's made, so its amount financed can differ from the
  term's by a day's interest. See the **Repayment Disclosures** guide.
