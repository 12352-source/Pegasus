# Payments

The Payments page posts a borrower's payment to a loan, shows the payoff amount, and lists every payment with how
it was applied. Payments are never edited or deleted: a wrong one is reversed. The page can also post one payment
to a whole **billing group** and split it across the group's loans.

![The Payments page with a loan's payments listed](images/payments.png)

## Before you start

- You need to see at least one payment field for the page to be in the menu.
- To post a payment you need **Payment › Add new records**. To reverse one you need **U** on **Payment › Is
  Reversed**.
- To post to a billing group you also need to see the **Billing Groups** page, and **Add new records** on both
  **Group Payment** and **Payment**. To reverse a group payment you need **U** on **Is Reversed** for both.
- Only **active** loans take payments.

## How to post a payment to a loan

1. In the left menu, open **Servicing** and click **Payments**. (Or open the loan on the Loans page and use its **Payments** tab link.)
2. Type the **Loan number** and click **Show payments**. You see the principal balance, interest accrued, late
   fees owed and next payment due.
3. Under **Post a payment**, type the **Amount ($)**.
4. Check the **Effective date**. It's the day the payment counts for interest, and it pays interest through the day
   before. It starts as today and can't be in the future.
5. Pick the **Source**: **Check**, **ACH** or **Other**.
6. Leave **Applied as** on **Standard: late fees, other fees, interest, principal**, unless you've been told to use a payment code.
7. Click **Post payment**. You see **Payment of … posted.**

## How to pay off a loan

1. Show the loan and set the **Effective date**.
2. Under the form, read **Payoff on …**. That is everything owed on that date.
3. Click **Use payoff amount** to put it in **Amount ($)**, then click **Post payment**.

## How to post a backdated payment

1. Set the **Effective date** to the day the payment should count, for example the day the check arrived.
2. If interest has already been charged for that date, you see **This date is in the past: interest from … on, and
   any later payments, will be recalculated.**
3. Post the payment as usual. Pegasus redoes the interest and any later payments for you.

## How to reverse a payment

1. Show the loan. In the **Payments** table, click **Reverse** on the payment's row.
2. Choose **Why** the payment is being reversed: **Returned (insufficient funds)** for a bounced check or an ACH debit the bank sent back, **Posted by mistake**, or **Other**. You must choose one.
3. If you chose **Returned** and the loan's program charges a returned payment fee, a box **Charge the returned payment fee** appears, ticked, with the amount. Untick it if the fee shouldn't be charged this time. You need **Loan Fee › Add new records** to see it. Each payment can be charged the fee only once.
4. Click **Yes, reverse** (or **No** to keep the payment).

You see **Payment reversed.** (or **Payment reversed and the returned payment fee charged.**) followed by *The loan's balances and any later payments have been recalculated.* The reversed
payment stays in the list with its amounts crossed out in red, a bold **REVERSED** label and the reason under it. The Loans page's
**Payments** tab shows reversed payments the same way.

**Forgiving a loan by hand.** Choose a payment code marked **Forgiveness, no cash** under **Applied as**. What Pegasus allows depends on the loan program's **How loans are forgiven** setting (Loan Programs): **No forgiveness** refuses it; **a fixed amount** takes any amount up to what is owed; **a percentage** takes an amount up to what is owed and never more than the original amount; **service obligation** (teaching, medical or other service) takes any amount up to what is owed, and a **Reason for the forgiveness** box appears and must be filled in. The reason goes on the loan's timeline.

A payment marked **Forgiveness, no cash** is a forgiveness, not money the borrower paid. To reverse one you also need **Forgiveness Batch › Reversed At Utc** set to **U**, and **Returned** isn't offered as a reason. A forgiveness that came from a **Forgiveness Batch** can't be reversed here: reverse it on that page, so the batch shows it.

## How to post one payment to a billing group

1. Type the borrower's **account number** and the **Billing group** number (50 to 74, the number on the bill's
   return stub) and click **Post to billing group**. (Or click **Post a payment to this group** on the Billing
   Groups page.) You see the group's active loans with each one's **billed amount** (or scheduled payment, before
   there is a bill) and **Share**. A payment is split by what each loan was billed on the group's latest bill, so a
   loan that is behind gets more.
2. Under **Post a group payment**, type the **Amount ($)**, check the **Effective date** and **Source**, and pick
   **Applied as** if needed.
3. Click **Show the split**. A table shows each loan's **Piece**, how it would go to **Interest**, **Late fee** and
   **Principal**, and how its **Due date** would move (or **Paid off**).
4. If it's right, click **Post group payment**. You see **Group payment of … posted and split across the group's
   loans.**

If you change the amount, date or payment code, the split disappears: click **Show the split** again.

## How to reverse a group payment

1. Show the group (step 1 above). Under **Group payments**, click **Reverse** on the payment's row.
2. Choose **Why?**: **Returned (insufficient funds)** (the borrower's payment bounced or was returned), **Posted by mistake** or **Other**.
3. With **Returned (insufficient funds)**, if the loan program charges a returned payment fee and you have **Loan Fee › Add new records**, you also see
   **Charge one returned payment fee** with the amount and the loan it goes on. Tick it to charge it. It is **one fee for the whole
   group payment**, charged on the loan that got the **biggest piece**.
4. Click **Yes, reverse every piece** (or **No**).

The reason is kept on every loan's piece. Every loan's piece is reversed together. On a single loan's list, a piece shows
**Piece of group payment …** with a **Reverse it there** link instead of a **Reverse** button: a piece can't be reversed on its own.

## Good to know

- **Interest accrued** is in dollars and cents. Each day's interest is rounded to the cent (half up, so
  $0.136986 becomes $0.14) before it's added to the loan.
- **How a payment is applied:** late fees first, then returned payment fees, then skip tracing fees, then interest, then principal. The Payments table shows the returned and skip tracing parts together as **Other fees**, and the loan's owed amounts are listed above it. A payment code can put it all on
  one balance instead (principal only, interest only or late fees only). The hint under **Applied as** says what the
  code does and whether it moves the due date.
- **How the due date moves:** each scheduled payment's worth moves the due date a month. A smaller amount is
  counted as **paid toward** the next due date, and moves it once enough has come in (the loan program sets how
  close to the full payment counts). The money itself is always applied to the loan straight away.
- **The payment is more than the … the borrower owes on that date.** A payment can't be more than the payoff.
  With a payment code, it can't be more than the one balance the code pays.
- **The effective date can't be before the loan opened.**
- **This loan is PAIDOFF. Only active loans take payments; …** If the payoff was a mistake, reverse the payoff
  payment first.
- **This would change the … payment effective …, and it would no longer fit: … Reverse that payment first.** A
  backdated payment or reversal would make a later payment too big. Reverse that later payment first.
- The **Due date moved** column shows each payment's due date before and after. **Posted** is the day it was
  entered; **Effective** is the day it counts.
- **How a group payment is split:** by each loan's scheduled payment. Leftover cents go to the loan with the
  largest scheduled payment. A loan that would get more than it owes is paid off and the rest goes to the others.
