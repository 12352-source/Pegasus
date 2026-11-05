# Billing Groups

A billing group lets a borrower with several loans pay them all with **one payment** and get **one bill**. The
group holds one payment method, one bank account and one due day for all its loans. When a payment comes in for
the group, Pegasus splits it across the loans for you.

![The Billing Groups page with a group open](images/billing-groups.png)

## Before you start

- You need permission to see the **Billing Groups** page. To start a group, or add or take out loans, you also
  need **Loan › Billing Group Id** set to **U**. Ask an administrator if a button is missing.
- A group's loans must all have the **same borrower**, the **same lender** and the **same due day**. Their loan
  programs must also have the same *ACH debit days before due* and *Bill days before due*.
- A group holds at most **16 loans**.

## How to start a group

1. In the left menu, click **Billing Groups**.
2. Under **Start a group**, type the **loan number** of one of the borrower's loans.
3. Optionally type a **Description**, such as why the group was set up. It isn't printed on bills.
4. Click **Start group**.

The group takes that loan's borrower, lender, due day, payment method and bank account, so nothing about the
loan changes. The group's borrower, lender and due day can't be changed afterwards.

## How to add a loan to a group

1. Open the group (search for it, or click its number).
2. Under **Add a loan**, you see the borrower's other active loans with the same lender.
3. Click **Add** next to the loan.

If a loan can't join, the **Can it join?** column says why, for example *"It's due on day 15; the group's loans
are due on day 1. Change its payment terms first."* Fix that on the loan, then come back and add it.

If the group pays by ACH, the loan goes on ACH with the group's bank account, and gets the lender's ACH discount.

## How to take a loan out of a group

1. Open the group.
2. In the **Loans** table, click **Take out** next to the loan, then **Yes, take out**.

The loan keeps the payment method and bank account it had, and can then be changed on the Loans page.

## How to put a group on ACH, or change its bank account

1. Open the group and go to the **ACH** section.
2. Type the **Routing number** and **Account number**.
3. Click **Sign up for ACH** (or **Save bank details** if it's already on ACH).

Every loan in the group goes on ACH with these details. Each loan gets the lender's ACH discount the first time.
To stop, click **Take off ACH**, then **Yes, take off ACH**: every loan goes back to paper billing and its rate goes
back up by the discount.

## How to post a payment for the whole group

1. Open the group and click **Post a payment to this group** (below the Loans table).
2. On the Payments page, type the **Amount**, check the **Effective date** and **Source**, and click **Show the split**.
3. Check how the money is split across the loans, then click **Post group payment**.

See the **Payments** guide for more about posting and reversing group payments.

## Good to know

- **How the split works:** each loan gets its share of the payment by its scheduled payment. For example, a $100
  loan and a $50 loan share a $90 payment as $60 and $30. Leftover cents go to the loan with the largest scheduled
  payment. If a loan's share is more than it owes, it's paid off and the rest goes to the other loans.
- The **Share of a payment** column shows each loan's percentage today. It changes when a loan's payment terms change.
- A loan that's **paid off or closed** stays listed but isn't billed or paid with the group. If the payoff is
  reversed, it's back in the group by itself.
- While a loan is in a group, its payment method and bank account can't be changed on the Loans page, and new
  payment terms that would move its due day are refused. Take it out of the group first.
