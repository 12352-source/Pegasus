# Delinquency Actions

A loan program's **late schedule** says what to do when a loan is so many days late: send an email, send a letter, or ask staff to call.
Each time a loan reaches a step, Pegasus records an **action**. This page lists those actions and how they turned out. It is read-only: a
call's outcome is recorded on the **Call Queue** page. A loan's own actions are on its **Delinquency** tab on the Loans page.

![The Delinquency Actions page](images/delinquency-actions.png)

## Before you start

- You need to see the **Delinquency Action** fields to open the page. It is in the left menu under **Collections** as **Delinquency Actions**.

## How to find actions

1. In the left menu, open **Collections** and click **Delinquency Actions**.
2. Optionally fill in the **Loan number**, the **Action** (Email, Staff call or Letter), the **Status** and a **From** and **To** date. The
   dates are the days the actions came due.
3. Click **Search**. The newest 500 matching actions show. Narrow the search to see others.

## What each column means

| Column | Meaning |
|--------|---------|
| **Loan**, **Borrower** | The loan (click to open it) and its borrower |
| **Action** | **Email**, **Staff call** or **Letter** |
| **At days late** | The late-schedule step that fired, for example 10 |
| **Date** | The day it came due |
| **Status** | **Waiting** (a call for staff), **Done**, **Failed** or **Cancelled**. *Failed, will retry* means it is tried once more tonight. *(step re-armed)* means the loan fell back below the step, so the step can fire again later |
| **Result** | How it went: sent, spoke with the borrower, left a message, no answer, bad number |
| **Done by** | *System* for emails and letters, or the staff member who recorded a call |
| **Tries** | How many times it was tried (at most 2) |
| **Notes** | For an email or letter, who it went to or why someone was skipped, for example *Cosigner: skipped (No mailing address on file)*. For a call, the notes staff typed |

## Good to know

- Emails and letters go to the **borrower and the cosigner**. Someone with no email address or mailing address (or an address marked
  returned mail) is skipped, and the reason is in **Notes**. If nobody could be reached the action shows **Failed**: that is the list
  to work through to fix addresses and emails.
- A **Cancelled** call means the borrower caught up before anyone called.
- Nothing is sent or called while a borrower has an open identity theft claim covering the loan.
