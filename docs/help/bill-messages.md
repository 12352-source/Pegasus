# Bill Messages

A bill message is a short notice printed in the **Account Messages** box of a lender's monthly bills, for
example an office closure or a reminder about a new payment address. You choose the lender, optionally one
program, and the dates the message prints.

![The Bill Messages page with a message open](images/bill-messages.png)

## Before you start

- You need to see the **Bill Message** fields to open the page. Fields set to **N** are hidden, fields set to
  **I** are shown but locked, and fields set to **U** can be changed.
- To add a message you need **Bill Message › Add new records**. To delete one you need **Bill Message ›
  Delete records**. Ask an administrator if a button is missing.
- The lender (and the program, if you pick one) must already be set up on the **Lenders** and **Loan
  Programs** pages.

## How to find a message

1. In the left menu, open **Controls** and click **Bill Messages**.
2. Choose a **Lender** to see only its messages, or leave it on **All**.
3. Tick **Printing today** to see only the messages whose dates cover today.
4. Click the message's **Title** in the list to open it.

The **Program** column says **All** for a message that prints on all the lender's programs. A **To** of
**—** means the message has no end date.

## How to add a message

1. Click **Add a message**. If you chose a lender in the filter, it's already filled in.
2. Choose the **Lender**.
3. Choose the **Program**, or leave it on **All the lender's programs**.
4. Check the **From** date (it starts as today). This is the first billing date the message prints on.
5. Type a **To** date, or leave it blank to keep printing until you change it.
6. Type the **Title** and the **Message** (plain text, up to 1,000 characters).
7. Click **Add message**. You see *"Message added."*

## How to change or stop a message

1. Open the message.
2. Change what you need. To stop it printing, type a **To** date.
3. Click **Save**. You see *"Message saved."* Click **Close** to leave without saving.

## How to delete a message

1. Open the message and click **Delete**. You see *"Message deleted."*

A message that has already printed on bills can't be deleted, so the record shows what borrowers were sent.
You see *"This message has been printed on bills, so it's kept for the record. Give it an end date instead."*

## Good to know

- **Dates are bill dates.** The message prints on bills **made** from the **From** date through the **To**
  date, not bills due in that time. Bills are made a set number of days before each due date (the program's
  *Bill days before due*, usually 21), so plan ahead.
- **One message per bill.** The bill has room for one message. When more than one covers a bill:
  - a message for the bill's program wins over one for all the lender's programs, then
  - the one with the newest **From** date wins.
- **Grouped bills.** A billing group's loans can be on different programs. A program message is used on a
  group's bill only if it covers every loan on that bill. Otherwise the lender-wide message prints.
- **Overlap warning.** If two messages for the same lender and program cover the same dates, the page shows
  a notice like *"Spring hours" and "Holiday closure" overlap for LENDER1: only the newer one prints.* Give
  one of them an end date if that's not what you want.
- Changing a message doesn't change bills already made. To send a corrected bill, re-make it on the **Billing
  Statements** page.
- Messages you'll get when saving: *"Choose a lender."*, *"Program ... doesn't belong to that lender."*,
  *"Enter a title."*, *"Enter the message."* and *"The end date can't be before the start date."*
