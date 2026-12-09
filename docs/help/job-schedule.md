# Job Schedule

Pegasus runs jobs on a schedule: the nightly interest, late fees, deferments, forgiveness, bills, ACH files and letters, and the jobs that run every 15 minutes. This page shows **when each job runs** and lets people with the permission change it, turn a job off or on, or run one right now.

![The Job Schedule page with each job, when it runs, its next run and its last result](images/job-schedule.png)

## How it works

A **heartbeat** looks at this list **every minute** and starts the jobs that are due. So a change here takes effect within a minute, and nobody has to change anything on the server. The page shows when the heartbeat last ran. If it hasn't run for 10 minutes, the page says **The heartbeat has stopped**, the status light under your name turns red, and no job will start until it runs again.

## Before you start

- You need to see at least one **Job Schedule** field to open the page.
- To change a time or turn a job on or off you need **Job Schedule › Is Enabled, Schedule Type, Time Of Day and Interval Minutes** set to **U**.
- To use **Run now** you need **Job Schedule › Run Requested At Utc** set to **U**.

Every change is kept in the change history with who made it.

## How to change when a job runs

1. In the left menu, open **Controls** and click **Job Schedule**.
2. On the job's row, choose **Daily at** and pick a time, or choose **Every so many minutes** and type how many (from 5 to 1440, counted from midnight).
3. Click **Save** on that row. You see what was saved. The **Next run** column shows when it will start next.

Times are in the business time zone (Central). When the clocks go forward, a job set for a time that doesn't exist that night runs at the first moment after it; when they go back, a job set for a time that happens twice runs once.

## How to turn a job off or on

Untick **On** and click **Save** to take a job off the schedule. Nothing is deleted: its settings and its history stay, and it can still be run with **Run now**. Tick **On** and **Save** to put it back; it waits for its next time and does not run at once.

## How to run a job now

Click **Run now** on the job's row. The next heartbeat, within a minute, starts it, and the row says **Run now asked for**, then **Running now**. The result appears on **Job Runs**. It works for a job that is off too. You can't ask for a job that is already asked for or running.

## What the page warns about

The nightly jobs depend on each other, so they should run in this order: interest, late fees, deferments, forgiveness, bills, ACH files, letters. The page **warns, but never blocks**, when:

- a job is set to run at or before a job it depends on (for example bills before the late fees);
- a nightly job is off. The warning says what stops: for example *Accrual is off. Interest is not being charged.*;
- a nightly job is not set to run daily.

## What the heartbeat does and doesn't do

- A job is never started while its previous run is **still running**: that time is skipped.
- If the heartbeat was **not running** when a job was due and comes back **more than 4 hours late**, the run is **skipped** rather than run at the wrong time of day. A **Warning** is recorded on **Job Runs**, and you can use **Run now** if it is still needed.
- Two heartbeats can never start the same job twice.

## Good to know

- A job started by hand (**Run now**, or on the server) is recorded on **Job Runs** like any other.
- This page doesn't change what a job does, only when it runs.

## When NexusOrchestrator runs the jobs

A site can use **NexusOrchestrator** instead of the heartbeat (an administrator sets this up; it is one or the other, never both). The page then says so, and works the same way for you:

- **Save** changes the job in Nexus too. If Nexus can't be reached, the change is still kept here and the page says Nexus was not updated; it is put right the next time the page opens and Nexus answers.
- A change made directly in Nexus is **put back** to what this page says, and the page tells you when it did.
- **Run now** asks Nexus to start the job, which runs it the usual way: its result appears on **Job Runs** and a warning still shows the yellow light.
- There is no heartbeat time. If Nexus does not answer, the page says **Nexus is not working**, the status light turns red, and no job will start.
- The computer Nexus runs on must be set to the business time zone (Central), or the times on this page will not match when the jobs really run.
- You can change a job's time, turn it off or on, and run it now. You **cannot add a new job or delete one** from this page: it manages the nine standard jobs, which are added to Nexus for you. Jobs of your own are added in Nexus itself and are left alone. Full steps and questions are in the guide *Using NexusOrchestrator as the scheduler*.
