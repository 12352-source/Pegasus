# Deferment Types

A deferment is a period when a loan has **no payment due**, for example while the borrower is in school. Interest still adds up during every
deferment, and it is never added to the principal. The **Deferment Types** page keeps the list of kinds of deferment: in school, forbearance,
military, medical, unemployment, and any others your administrators add.

## Before you start

- You need to see at least one **Deferment Type** field for the page to be in the menu. Fields set to **N** are hidden, fields set to **I** are
  shown but locked, and fields set to **U** can be changed.
- To add a type you need **Deferment Type › Add new records**. To delete one you need **Deferment Type › Delete records**.
- Plan a new type carefully: once it's added, its **Code** can't be changed.
- A type only matters to a loan once its **loan program** allows it. See **How a loan program uses deferment types** below.

## How to add a deferment type

1. In the left menu, open **Controls** and click **Deferment Types**.
2. Click **Add a deferment type**. A new row appears at the top.
3. Type the **Code**, for example *FORBEAR*. Use letters, digits, dashes and underscores. Letters are saved as capitals.
4. Type a **Description** that staff will recognise, for example *Forbearance*.
5. Tick **Needs special permission** if only some staff should be able to put a loan into this type (see below).
6. Under **Days before the end that repayment terms and the disclosure are made**, type how many days before a deferment of this type ends the
   nightly run makes the new repayment terms and sends the borrower the repayment disclosure and an email. Type 0 for the day it ends.
7. Leave **Active** ticked so the type can be chosen.
8. Click **Add** on that row. You see *"Deferment type … saved."* Click **Cancel** to drop the row instead.

## How to change or retire a type

1. Change the **Description**, **Needs special permission**, the days or **Active** in the type's row.
2. Click **Save** on that row.

A type that loans have used can't be deleted: untick **Active** instead. It then can't be chosen for new deferments, and old ones keep it. A type that a
loan program allows can't be deleted either: take it off the program first.

## How a loan program uses deferment types

On the **Loan Programs** page, under **Deferment**:

- **Deferment types this program allows.** Tick the types and click **Save allowed types**. Staff can only put a loan of this program into one of these.
- **New loans start in.** Pick one allowed type, or **None (straight into repayment)**. A loan of this program that is loaded afterwards starts
  deferred in that type: it has no payment terms and no payment is due until repayment starts. This is also how a loan that arrives "in grace" is set up.
- **Repayment notice email.** An email template emailed to the borrower, with the repayment disclosure, when the repayment terms are made ahead of the end of a deferment. Optional.
- **Default deferment (months).** If a deferred loan arrives without a repayment date, repayment starts this many months after it was loaded. If this is empty
  or 0, the sender must give the date, and a loan without one is refused.

## Who can grant a restricted type

A type marked **Needs special permission** (forbearance, for example) can only be granted by staff whose **Loan Deferment › Is Restricted Type** is set to **U**.
Give that to managers only if that is how your site works. Every deferment is recorded with who granted it, when, its type and its dates.

## Good to know

- **A deferred loan** shows the status **DEFERRED** and **Repayment starts** with its date on its Balances tab. It isn't billed, gets no late fee, late
  email, letter or call, and has no due date. Payments are still accepted and pay interest first; they don't end the deferment.
- **Interest always accrues** during a deferment, under every type, and has to be paid back.
- **No type has a maximum length.** The control is the permission above, not a limit.
- **Code is already used.** Another type has that code. Pick a different one.
- **Loans have been deferred with this type, so it can't be deleted.** Untick **Active** instead.
