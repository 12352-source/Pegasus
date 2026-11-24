# ACH Exceptions

The ACH jobs do most of their work on their own. This page lists what needs a person, **oldest first**. An item leaves the list when it is handled: type what was done and click the button.

![The ACH Exceptions page with the list of returned debits that can be retried, and the returns to look at](images/ach-exceptions.png)

## Before you start

- You need to see at least one **Ach Return** field to open the page.
- To mark an item handled you need **Ach Return › Resolved Date** (or **Ach Entry** or **Ach File**) set to **U**. To apply or reject a notification of change you need
  **Ach Notification Of Change › Status** set to **U**, and to be allowed to change the loan's or billing group's bank details. Ask an administrator if a button is missing.

## What can be on the page

Each part appears only when it has something to show. The **Days** column is how long the item has waited. An item that has waited more than 2 banking days is marked **(aged)**, and the top of the page counts them. Handle those first.

### Returned debits that can be retried

The bank returned these debits for a reason whose return rule says **Retry** (for example R01 insufficient funds), and they still have tries left. Pegasus never tries again by itself.

1. Look at **Tries left**, the amount and the borrower.
2. Optionally type why in **Why try again**, then click **Retry in the next file**.
3. The retry goes in the next night's file, for the **same amount**, as its own batch marked *RETRY PYMT*. It posts as a payment on its day. On **ACH Files** it shows as *(retry)*.
4. To change your mind before the file is built, click **Cancel the retry**.

A retry is refused if the borrower now owes **less** than the returned debit (for example they paid another way), if the borrower is no longer on ACH, or if it is more than 180 days since the original debit. The reason is shown on the row. A debit is tried again at most as many times as its return rule says, and never more than 2. You need **Ach Entry › Retry Requested Date** set to **U** to see the button.

### Returns to look at

The bank returned these debits, and either the return rule for the code says a person looks, or Pegasus couldn't match or reverse them:

- **No matching debit**: no debit Pegasus built has that trace number. Check the file and the bank.
- **Amount differs**: the bank returned a different amount than the debit. Nothing was reversed; look into it.
- **Review** (for example R07 authorization revoked, R10 not authorized): the payment was reversed and the borrower was taken off ACH. Contact the borrower or Compliance as your procedure says.

- **Prenote returned** (for example R03 no account, R04 invalid account number): the bank rejected the $0 test entry, so the borrower was taken off ACH and no debit was sent. Correct the bank details with the borrower, then sign them up for ACH again on the Loans or Billing Groups page; the new details get a new prenote.

To handle one, type what was done in its **What was done** box and click **Mark handled**.

### Notifications of change

The bank went through with these debits and says the borrower's bank details should change for the next ones. **Nothing changes until you apply one.**

1. Read the change. **C01** is an incorrect account number, **C02** an incorrect routing number, **C03** both, **C05** checking or savings.
2. Click **Apply** to update the bank details. They change just as if you had changed them on the Loans or Billing Groups page, and the history records it without showing a number in full.
3. For any other change code, Pegasus can't apply it. Update the details by hand if the change is right, then type a note and click **Reject**.
4. To turn a change down, type why in the note box and click **Reject**.

### Debits that couldn't be posted

The bank was sent the debit, but Pegasus couldn't post the payment, for example because the loan was paid another way first. Decide what to do about the money, then mark it handled.

### Files with a problem

A bank file that was **refused whole** (its totals were wrong, so nothing in it was applied), or a debit file that was built but **couldn't be written** to the outbound folder. For a refused file, ask the bank to send it again. For a failed write, download the file from **ACH Files** and give it to the transmissions team. Then mark it handled.

## Good to know

- Marking an item handled does not change the money. A returned payment is already reversed, and a returned debit is never tried again for you.
- The list is empty when nothing needs a person: you see *"There is nothing that needs a person."*
