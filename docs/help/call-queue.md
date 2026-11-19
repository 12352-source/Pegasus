# Call Queue

When a loan reaches a **Staff call** step of its program's late schedule, the call waits here for someone to make it. The Call Queue
lists those calls, oldest first, with the borrower's phone numbers. You call, then record what happened.

![The Call Queue page with a call waiting](images/call-queue.png)

## Before you start

- You need to see the **Delinquency Action** fields to open the page. It is in the left menu under **Collections** as **Call Queue**.
- To record a call you need **Status** and **Outcome** set to **U** under **Delinquency Action**. Without them you can see the queue but
  not record calls. Ask an administrator if the **Save** button is missing.

## How to work the queue

1. In the left menu, open **Collections** and click **Call Queue**.
2. Each row is one loan: the **Loan** (click it to open the loan), the **Borrower** and account number, their **Phone numbers**
   (the borrower's first, the main number marked, then the cosigner's), **Days late** and **Past due** as they are now, **Since** (when the
   call came due) and **Tries** so far.
3. Call the borrower. Under **Record the call**, choose what happened:
   - **Spoke with the borrower**: the call is done.
   - **Left a message**: the call is done.
   - **No answer**: the call comes back to the queue **once**, tomorrow. If nobody answers the second time, it's finished as failed.
   - **Bad number**: the call is not tried again. Fix the phone number on the **People** page.
4. Optionally type **Notes**, such as *Will pay Friday*.
5. Click **Save**. You see, for example, *"Recorded: left a message on loan 00000026."* and the call leaves the queue.

To find one loan's call, type its number under **Loan number** and click **Find**; click **Show all** to go back to everything.

## Good to know

- A call is only made while the loan is still late. If the borrower catches up first, the call is **cancelled** and disappears.
- A loan whose borrower has an open identity theft claim covering it isn't called. Its calls don't show.
- A call that someone else already recorded can't be recorded again: *"This call has already been recorded."*
- Who recorded a call, and when, shows on the **Delinquency Actions** page and the loan's **Delinquency** tab.
- Everyone who can see the queue sees every call. Calls aren't assigned, so tell colleagues which ones you are taking.
