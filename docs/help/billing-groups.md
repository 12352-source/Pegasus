# Billing Groups

A billing group lets a borrower with several loans pay them all with **one payment** and get **one bill**. The
group holds one payment method, one bank account and one due day for all its loans. When a payment comes in for
the group, Pegasus splits it across the loans for you.

**Every active loan is in a group.** Pegasus puts a loan in one when it is loaded, so nobody has to set groups up:

- A borrower's **first loan goes in group 50**.
- A later loan joins the **lowest group it fits**. It fits if it has the same lender, due day, *ACH debit days
  before due* and *Bill days before due* as the group's loans, the group has room (16 loans), and it pays the
  same way (paper, like a new loan). If it doesn't fit any, it starts the **next number** (51, 52 and so on).
- A borrower's groups are numbered **50 to 74**. The number is the borrower's own, so every borrower has a group 50.
  The number is printed on the bill's return stub after the account number, like `0000012345-B-50`, so a payment
  that comes back can be matched to its group.

A borrower with four loans can have two in each of two groups. Use the Billing Groups page to change that.

![The Billing Groups page with a group open](images/billing-groups.png)

## Before you start

- You need permission to see the **Billing Groups** page. To move loans between groups you also need
  **Loan › Billing Group Id** set to **U**, and to make a new group, **Add new records** on Billing Group. Ask an
  administrator if a button is missing.
- A group's loans must all have the **same borrower**, the **same lender** and the **same due day**. Their loan
  programs must also have the same *ACH debit days before due* and *Bill days before due*.
- A group holds at most **16 loans**, and a borrower can have at most **25 groups** (50 to 74).

## How to find a group

1. In the left menu, open **Billing** and click **Billing Groups**.
2. Type the borrower's **account number** and the **group number** (50 to 74), or the start of the borrower's name,
   and click **Search**.
3. Click the group's number to open it.

## How to move a loan to a group of its own

Use this to bill a loan separately, for example when its borrower wants two bills.

1. Under **Move a loan to a new group**, type the **loan number**.
2. Optionally type a **Description**, such as why the group was set up. It isn't printed on bills.
3. Click **Move to a new group**. Or open the loan's group, click **Move to a new group** next to the loan in the
   **Loans** table, then **Yes, move it**.

The new group takes the next free number and the loan's borrower, lender, due day, payment method and bank account,
so nothing about the loan changes. A loan that is already alone in its group can't be moved: *"Loan … is already
alone in billing group 50."*

## How to move a loan into a group

1. Open the group you want it in.
2. Under **Add a loan**, you see the borrower's other active loans with the same lender, and the group each is in
   now.
3. Click **Add** (or **Move here**, for a loan that is in another group) next to the loan.

If a loan can't join, the **Can it join?** column says why, for example *"It's due on day 15; the group's loans
are due on day 1. Change its payment terms first."* Fix that on the loan, then come back and move it.

If the group pays by ACH, the loan goes on ACH with the group's bank account and gets the lender's ACH discount.
That is why a **new loan never joins an ACH group by itself**: it starts its own group, and you move it in when
the borrower has agreed.

A group left with no loans, and no bills or payments on file, is removed so its number can be used again.

## How to put a group on ACH, or change its bank account

1. Open the group and go to the **ACH** section.
2. Type the **Routing number** and **Account number**, and choose the **Account type**: **Checking** or **Savings** (the ACH file needs it).
3. Click **Sign up for ACH** (or **Save bank details** if it's already on ACH).

Every loan in the group goes on ACH with these details. Each loan gets the lender's ACH discount the first time.
To stop, click **Take off ACH**, then **Yes, take off ACH**: every loan goes back to paper billing and its rate goes
back up by the discount.

A loan that is **alone in its group** can also be put on ACH from its own **ACH** tab on the Loans page. The group
follows it.

## How to post a payment for the whole group

1. Open the group and click **Post a payment to this group** (below the Loans table). Or, on the Payments page, type
   the borrower's **account number** and the **group number** and click **Post to billing group**.
2. On the Payments page, type the **Amount**, check the **Effective date** and **Source**, and click **Show the split**.
3. Check how the money is split across the loans, then click **Post group payment**.

See the **Payments** guide for more about posting and reversing group payments.

## Good to know

- **How the split works:** each loan gets its share by what it was **billed** on the group's latest bill made on or
  before the payment's effective date (past due + current due + late fees). For example, if loan A is billed
  $300 ($100 current and $200 past due) and loan B is billed $50, a $350 payment is split $300 and $50: a loan that
  is behind gets more. Leftover cents go to the loan with the largest bill. If a loan's share is more than it owes,
  it's paid off and the rest goes to the other loans.
- **Before the first bill** (or for a loan that isn't on the bill yet), the split uses each loan's **scheduled
  payment** instead. The **Billed (or scheduled)** column shows what each loan is split by today.
- The **Share of a payment** column shows each loan's percentage today. It changes when a new bill is made.
- A loan that's **paid off or closed** stays listed but isn't billed or paid with the group. If the payoff is
  reversed, it's back in the group by itself.
- While a loan is in a group **with other active loans**, its payment method and bank account can't be changed on
  the Loans page, and new payment terms that would move its due day are refused. Move it to a group of its own
  first. A loan alone in its group can change both, and the group follows it.
