# Forgiveness Batches

A forgiveness batch is a **saved list of loans to forgive**, each with the amount that will be forgiven. You make the list on the **Forgiveness Query** page, look at it here as a preview, and then **submit** it. Submitting does not forgive anything by itself: the nightly run posts exactly the saved list, loan by loan.

![The Forgiveness Batches page showing a saved batch with its preview and the submit controls](images/forgiveness-batches.png)

## Before you start

- You need to see at least one **Forgiveness Batch** field to open the page.
- To save a list from the query you need **Forgiveness Batch › Add new records**, and to be able to use the **Forgiveness Query**.
- To submit or discard a batch you need **Forgiveness Batch › Status** set to **U**. To reverse a forgiveness you need **Forgiveness Batch › Reversed At Utc** set to **U**. Ask an administrator if a button is missing. Nobody else has to approve a batch you submit: it is logged with your name and the time.
- The loan program must forgive by **a fixed amount** or **a percentage**, and have a **forgiveness payment code** (see **Loan Programs**; the code is one marked **Forgiveness** on **Payment Codes**). A batch is for **one** loan program.

## How to make a batch

1. Open **Forgiveness Query** and choose **one loan type**. Narrow the list with the other filters and click **Show loans**.
2. Under **Save as a batch**, fill in what the program's method needs:
   - **Fixed amount**: the same dollar amount for every loan.
   - **Percentage**: a percentage of each loan's **original amount**, rounded to the cent. If that is more than the loan owes, it is cut to what is owed.
3. Optionally type a **Reason**, then click **Save as a batch**. You are taken to the batch here. **Nothing is forgiven yet.**

A loan is **left out**, with the reason on its row, when it is paid off or closed, owes nothing, owes less than a fixed amount, or is already in another batch that has been submitted.

## How to look at a batch

1. In the left menu, open **Servicing** and click **Forgiveness Batches**.
2. Click **Show** on a batch's row. You see what the list was made from, who saved it and when, the count and the total, and every loan with its balance, what will be forgiven and the result.

## How to submit a batch

1. Open the saved batch and check the list and the total.
2. Tick **I have looked at the list and the total**, then click **Submit the batch**.
3. Each loan is checked again. A loan that no longer qualifies (for example it was paid off since you saved the list) is left out, and you are told how many. If no loan is left, the batch is not submitted.
4. The batch becomes **Submitted, waiting for the nightly run**. It shows who submitted it and when. The nightly run posts it.

## How to reverse a forgiveness

A posted batch can be reversed if a forgiveness was a mistake. Reversing puts a loan's balances back as if the forgiveness had not been posted. The forgiveness payment **stays in the loan's history**, marked reversed, and the loan's timeline says it was reversed. A loan that the forgiveness had paid off is active again.

1. Open the posted batch. You need **Forgiveness Batch › Reversed At Utc** set to **U**; you don't need any other permission.
2. Under **Reverse the forgiveness**, type **why** it is being reversed. A reason is required. Tick **It was forgiven by mistake** if that is the reason.
3. To reverse **one loan**, click **Reverse** on its row. To reverse **everything still forgiven**, click **Reverse the whole batch** and then **Yes, reverse the batch**.
4. You see how many loans were reversed. A loan that couldn't be reversed (for example someone changed it a moment ago) is listed and **stays forgiven**; reverse the batch again to try it. When no loan is left forgiven, the batch becomes **Reversed**, with who reversed it, when, and why.

A forgiveness that was posted by hand, not from a batch, is reversed on the **Payments** page like any payment (you also need that page's permission). A forgiveness that belongs to a batch can't be reversed there: use the batch, so the batch shows it.

If the forgiveness was already counted on a year-end tax form, the reversal is picked up by the year-end run, which works the year's total out again and writes a correction.

## How to discard a batch

If you don't want a saved batch, click **Discard the batch**. It is **kept**, marked discarded, and can't be submitted. A submitted batch can't be discarded.

## Good to know

- **The nightly run** posts a submitted batch at about 00:55: one forgiveness payment for each loan on the list, using the loan program's **forgiveness payment code**. Each loan is checked again first; a loan that no longer qualifies is left out, with the reason on its row. When every loan is done the batch becomes **Posted**, with its real count and total. A loan that can't be posted stays on the list with a note and is tried again the next night.
- The forgiveness is posted like a payment: late fees first, then interest, then principal. It is recorded as **non-cash**, and it is not counted as a payment by the borrower: it doesn't change the date last paid or the due date, and it isn't listed as a payment received on the next bill.
