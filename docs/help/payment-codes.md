# Payment Codes

Payment codes are the choices staff pick from when posting a payment. Each code decides where the money goes
(the standard way, or all of it to one balance) and whether the payment moves the loan's due date.

![The Payment Codes page listing the codes](images/payment-codes.png)

## Before you start

- You need to see at least one **Payment Application Code** field to open the page. Fields set to **N** are
  hidden, fields set to **I** are shown but locked, and fields set to **U** can be changed.
- To add a code you need **Payment Application Code › Add new records**. To delete one you need **Payment
  Application Code › Delete records**. Ask an administrator if a button is missing.
- Plan a new code carefully: once it's added, its **Code** and **Applied to** can't be changed.

## How to add a payment code

1. In the left menu, open **Controls** and click **Payment Codes**.
2. Click **Add a payment code**. A new row appears at the top of the table.
3. Type the **Code**, for example *PRIN-ONLY*. Use letters, digits, dashes and underscores only. Letters are
   saved as capitals.
4. Type a **Description** that tells staff when to use it.
5. Choose what it's **Applied to**:
   - **Standard (late fees, other fees, interest, principal)**
   - **Principal only**
   - **Interest only**
   - **Late fees only**
6. Leave **Moves due date** ticked if a payment with this code should count toward the next due date. Untick
   it if it shouldn't (for example, an extra principal payment).
7. Tick **Forgiveness** only for a code used to forgive a balance. A forgiveness code must be applied the standard
   way and must have **Moves due date** unticked (a forgiveness isn't a payment by the borrower), and what it posts is counted for year-end tax reporting. Once a payment has been posted with the code,
   this can't be changed.
8. Leave **Active** ticked so staff can choose it.
9. Click **Add** on that row. You see *"Payment code ... saved."* Click **Cancel** to drop the row instead.

## How to change a code

1. Change the **Description**, **Moves due date** or **Active** in the code's row.
2. Click **Save** on that row.

The change applies to payments posted from then on. Payments already posted keep what the code said when they
were posted.

## How to stop a code being used

1. Untick **Active** in the code's row.
2. Click **Save**.

Only active codes can be chosen when posting a payment. Payments already posted with it aren't affected.

## How to delete a code

1. Click **Delete** in the code's row. You see *"Payment code ... deleted."*

A code that payments have been posted with can't be deleted. You see *"Payments have been posted with this
code, so it can't be deleted. Untick Active to stop it being used."*

## Good to know

- **No code = standard.** A payment posted without a code is applied the standard way (late fees, then
  interest, then principal) and moves the due date. If the table is empty you see *"No codes yet: every payment is
  applied the standard way."*
- **Single-balance codes can't overpay.** A **Principal only**, **Interest only** or **Late fees only**
  payment can't be more than that balance on its effective date. Posting one that is, is refused.
- **Moves due date** unticked means the payment doesn't change the loan's next due date or count toward a
  partial payment. It still lowers the balance it's applied to.
- **Forgiveness** ticked marks the code as a forgiveness. It is not a payment of cash: it is how forgiven money is
  recorded, so the year-end forgiveness report can find it.
- **Backdating and reversals.** Each payment keeps what its code said when it was posted, so it's reapplied
  the same way if an earlier payment is backdated or reversed. If that would make a later single-balance
  payment too big for its balance, the backdate or reversal is refused, naming the payment that wouldn't fit.
  Reverse that payment first.
- Anyone who can post payments can use any active code. Loan loads (and later ACH debits) post without a code.
- Common messages when saving: *"Enter a code."*, *"Enter a description."*, *"A code can only have letters,
  digits, dashes and underscores."* and *"Payment code ... is already used."*
