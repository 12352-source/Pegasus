# ACH Files

Every night Pegasus builds each lender's **ACH debit file** from the ACH bills and puts it in the folder the transmissions team collects from. The bank's **return files** come back
through another folder and are loaded automatically every few minutes. The ACH Files page shows both kinds, lets you load a bank file by hand, and lets you download a copy.

Bank account numbers are never shown on this page. Each debit is named by its loan or billing group and by its trace number.

![The ACH Files page with the Daily totals panel and the list of debit and bank files](images/ach-files.png)

## Before you start

- You need to see at least one **Ach File** field to open the page. To download a copy of a file you need **Ach File › Content** set to **I** or **U**. To load a bank file by hand you need
  **Ach File › Add new records**, and, because a return reverses the payment, **Payment › Is Reversed** and **Group Payment › Is Reversed** set to **U**. Ask an administrator if a button is missing.
- To see the bank's settled amount and difference on the Daily totals you need **Ach Settlement › Settled Amount**; see "How to check the day's totals".

## How to see the files

1. In the left menu, open **Billing** and click **ACH Files**.
2. Pick a **Lender** and what to **Show** (debit files built, bank files loaded, or both), then click **Show files**. The newest 100 files are listed.
3. Click **Show** on a file's row to see its details below the list.

For a **debit file**, the details list every entry: who is debited (a loan, or a billing group and its borrower's account number), the **trace number**, the entry class (**PPD** or **WEB**), the
transaction code (**27** a checking debit, **37** a savings debit, **22** the offsetting credit of a balanced file, **28** or **38** a $0 prenote that tests a checking or savings account before the first debit, shown as "(prenote)"; a debit tried again after a return is marked "(retry)"), the amount, and what became of it:

- **Built**: waiting for its effective date.
- **Posted as a payment**: the debit's day came and the payment was posted.
- **Returned by the bank**: the bank returned it and the payment was reversed.
- **Problem**: it couldn't be posted. It is also on the **ACH Exceptions** page.

For a **bank file**, the details say how many entries were returned, how many were reversed, how many had no matching debit, and how many are for review.

## How to check the day's totals

The **Daily totals** panel at the top of the page is for the daily check. It has one row for each lender and each day debits were due, for the last 30 days (choose a lender in **Files** below and click **Show files** to see only that lender).

1. Look at the **Check** column. **OK** means every debit that was due is accounted for: posted as a payment, or returned by the bank. **Not due yet** is a file built for a later day. **Needs a look** means a debit is past its date and not posted, has a problem, or the bank's figure you typed in is different from net expected (see step 5). Open **ACH exceptions** and handle what you can.
2. **Debits sent** and **Amount sent** are what Pegasus put in the file. **Prenotes** are the $0 test entries, which are counted apart.
3. **Posted** is how many of those debits became payments, with their total. **Returned** and **Amount returned** are what the bank sent back.
4. **Net expected** is the amount sent less the amount returned. It is what the bank should settle for the day.
5. **Bank settled** is what the bank actually settled, which Pegasus can't read for itself: you type it in from the bank's report. Type the amount in dollars and cents (a day the bank settled nothing is **0**) and click **Save**.
   **Difference** is what the bank settled less net expected. It should be **$0.00**; anything else makes the day **Needs a look**. If a return arrives after you typed the figure, net expected changes and the difference shows it.
   Typing a new amount and saving again replaces the old one. You need **Ach Settlement › Settled Amount** set to **I** to see the figure and to **U** to type it, and **Ach Settlement › Add new records** to type the first figure for a day.

## How to download a copy of a debit file

1. Show the file as above and click **Download a copy**.
2. The file holds bank account numbers. Keep it safe and delete it when you're done.

The first download of a built file changes its status to *Built, downloaded*. The file is also in the outbound folder: the copy is for when you need one, or when the folder write failed.

## How to load a bank file by hand

Files in the inbound folder are loaded for you. Use this only for a file that came another way.

1. Under **Load a bank file by hand**, click **Choose file** and pick the return or notification-of-change file.
2. Click **Load the file**. You see what happened: how many returns were reversed, noted, unmatched or for review, and how many notices of change are waiting.

What the load does:

- Each returned entry is matched by its **trace number** to the debit Pegasus sent. The payment is **reversed** (it stays in the history), with the reason *Returned (insufficient funds)* and the bank's code.
- The **return rule** for that code decides what else happens (see **ACH Return Rules**). The program's returned payment fee is charged when the rule says so and the program has one.
- A file already loaded is recognised, and nothing is applied twice. A return already applied, even in another file, is skipped.
- A file whose totals are wrong is **refused whole**, and nothing in it is applied. It appears on the **ACH Exceptions** page.

## Good to know

- A **notification of change** never changes a payment. It waits on the **ACH Exceptions** page for someone to apply or reject it.
- Debits are made only from bills: a returned debit is not tried again by itself. Staff decide whether to ask the borrower to pay another way.
