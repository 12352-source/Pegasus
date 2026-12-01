# Job Runs

Pegasus runs jobs on a schedule: the nightly interest, late fees, deferments, forgiveness, bills, ACH files and letters, and the jobs that run every 15 minutes. Every run is written down here, with a result and what the job said, so you can check the night's work in one place.

![The Job Runs page with the status, the filters, the list of runs and one run opened](images/job-runs.png)

## The light under your name

If you can see this page, you also see a small **traffic light under your login name**, at the top right of every page. It has a word and a symbol as well as a colour:

| Light | Meaning |
|---|---|
| **✓ Jobs: OK** (green) | Every run is fine, nothing waits for review, and no job is late. |
| **▲ Jobs: Warning** (yellow) | A job worked but something needs a person, or a job hasn't run when it should have. |
| **✕ Jobs: Error** (red) | A job failed. |

Click it to open this page. It looks again every few minutes.

The light does **not** turn green by itself when a later run is clean. A warning or an error keeps it yellow or red until someone **marks it reviewed**, so a failure in the night is never missed.

## Before you start

- You need to see at least one **Job Run** field to open the page and to see the light.
- To mark runs reviewed you need **Job Run › Reviewed At Utc** set to **U**. Ask an administrator if the button is missing.

## How to check the night's results

1. Open **Job Runs** (or click the light). The page opens with **Not reviewed only** ticked, so it lists the warnings and errors waiting for you. If it says **No runs match**, and the status says **All scheduled jobs ran cleanly**, there is nothing to do.
2. Click **Show** on a run. You see its result, exit code, when and where it ran, a one-line summary and everything the job printed.
3. Read what it says. Do what the job asks, for example handle a bank file on **ACH Exceptions**.
4. Type what you found or did in **What you found or did**, and click **Mark reviewed**. The note is required. Your name, the time and the note stay with the run.
5. To clear several at once, type a note in **Note for every run below that is not reviewed** and click **Mark all shown as reviewed**. It marks only the runs in the list, with that one note.

## What the results mean

- **✓ OK**: the job finished cleanly (exit code 0).
- **▲ Warning**: the job worked, but something needs a person (exit code 1). For example a loan couldn't be posted, a bank file was refused, or a late fee couldn't be charged.
- **✕ Error**: the job failed (any other exit code): a bad setting, a site hook that failed (91 is the begin hook, 92 the end hook), or a crash. The run says why.

A run that is OK needs no review.

## Runs that had nothing to do

The jobs that run every 15 minutes, and the forgiveness run, usually find nothing to do. Those runs are kept as a small row for **a week**, and the list leaves them out. Tick **Include runs that had nothing to do** to see them. Every other run is kept for **13 months**.

## Late jobs

A job that has run before but hasn't run when it should have turns the light yellow, and the page names it: about **26 hours** for the nightly jobs, **1 hour** for the 15-minute jobs. It clears when the job runs again. A job that has never been recorded isn't expected.

## Good to know

- The runs come from the scheduled jobs on the server. A job started by hand on a developer's computer isn't recorded here.
- If the database can't be reached when a job finishes, the run is written to a file on the server instead (`C:\Services\SlsJobs\logs`), with the reason, so it isn't lost.
- Job output never contains Social Security numbers, driver license numbers or bank account numbers.
