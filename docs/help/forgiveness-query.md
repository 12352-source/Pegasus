# Forgiveness Query

This page finds the loans to look at when deciding whom to forgive. You narrow the list by loan type, status, interest rate, current balance and academic period, look at the loans, and download them as a CSV file. **Nothing is changed on this page.**

![The Forgiveness Query page with its filters and a list of loans](images/forgiveness-query.png)

## Before you start

- You need to see these fields: **Loan › Loan Number, Loan Status, Loan Type Code, Current Interest Rate and Principal Balance**, and **Person › First Name and Last Name**. Ask an administrator if the page is missing from the **Servicing** menu.
- To save the list as a batch you also need **Forgiveness Batch › Add new records**. To forgive a loan, a loan program needs a forgiveness method (see **Loan Programs**), and the forgiveness is posted with a payment code that has **Forgiveness** ticked (see **Payment Codes**).

## How to find loans

1. In the left menu, open **Servicing** and click **Forgiveness Query**.
2. Fill in only what you want to narrow by. Leave the rest empty.
   - **Loan type**: one loan program.
   - **Status**: Active, Paid off, Closed or Deferred.
   - **Interest rate from** and **to**: a range, in percent (for example 0 to 0 for every loan at 0%).
   - **Current balance from** and **to**: a range, in dollars.
   - **Academic period from** and **to**: pick a month and year in each box. A loan matches when its academic period starts in or after the first month and ends in or before the last. To find one month, pick it in both boxes.
3. Click **Show loans**. You see how many loans matched and the total of their current balances. Click **Clear** to start again.
4. Click a loan number to open the loan.

The list shows each loan's borrower, loan type, status, interest rate, academic period, original amount and current balance. The first 200 are shown on the page. The CSV has all of them.

## What "current balance" means

**Current balance** is the loan's principal balance, plus its unpaid interest, plus the late fees and other fees owed, as the nightly interest job last worked them out. It is the most that can be forgiven on a loan. The interest and fees are shown in the CSV as separate columns.

## How to download the list

1. Show the loans you want.
2. Click **Download CSV**. The file opens in Excel. It has the loan number, borrower, borrower account number, lender, loan type, status, interest rate, academic period start and end (as year and month), original amount, principal balance, interest owed, fees owed and current balance.

The file never holds a Social Security number or a bank account number.

## Good to know

- A loan with **no academic period** is left out as soon as either academic period box is filled in.
- The percentage method forgives a percentage of the **original amount**, which is why the list shows it.
- To forgive the loans on the list, choose one loan type and use **Save as a batch** under the list. It saves the list with each loan's amount and takes you to **Forgiveness Batches**, where you look at a preview and submit it. See that guide.
