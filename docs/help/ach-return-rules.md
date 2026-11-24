# ACH Return Rules

When the bank returns an ACH debit it gives a **return code**, such as R01 (insufficient funds). This table says what Pegasus does for each code. It is data you keep, not something built into the program.

In every case, Pegasus **reverses the payment** (it stays in the history) with the reason *Returned (insufficient funds)* and keeps the bank's code. The rule decides what happens next:

| What happens | Meaning |
|---|---|
| **Retry** | The borrower stays on ACH, and the debit may be tried again. Pegasus doesn't try again by itself: staff ask for it on **ACH exceptions** (see that guide), and the debit goes in the next night's file. |
| **Stop ACH** | The loan or billing group is taken off ACH, and the ACH rate discount is put back. |
| **Review** | As Stop ACH, **and** the return is listed on the ACH Exceptions page for a person. |
| **None** | Only the reversal and the record. |

A code that isn't in the table is treated as **Review**.

![The ACH Return Rules page, one row for each return code](images/ach-return-rules.png)

## Before you start

- You need to see at least one **Ach Return Rule** field to open the page. To add a rule you need **Ach Return Rule › Add new records**. To delete one you need **Ach Return Rule › Delete records**.
- The starting rules came from a reference list of the usual codes and are for the business and Compliance to confirm. Change them here when they decide.

## How to add a rule

1. In the left menu, open **Controls** and click **ACH Return Rules**.
2. Click **Add a return rule**. A new row appears at the top.
3. Type the **Code**: R and two digits, for example *R12*.
4. Type a **Description**.
5. Choose **What happens**. For **Retry**, also enter **Retries**, how many times the debit may be tried again (1 to 9).
6. Tick **Charge returned fee** if the program's returned payment fee should be charged for this code. It is charged only when the loan's program has a returned payment fee switched on.
7. Leave **Active** ticked. Click **Add** on that row. Click **Cancel** to drop the row.

## How to change a rule

1. Change the **Description**, **What happens**, **Retries**, **Charge returned fee** or **Active** in the rule's row.
2. Click **Save** on that row. The change applies to returns loaded from then on. A code can't be changed once it is added.

## How to delete a rule

1. Click **Delete** in the rule's row. Returns with that code are then treated as a review.

## Good to know

- **A group's debit is one debit.** When a billing group's debit is returned, every loan's piece is reversed, and one returned payment fee is charged for the whole group payment, on the loan with the biggest piece.
- **Retries** only matter for **Retry**. It is cleared for the other choices. A debit is never tried again more than 2 times, whatever number you enter.
