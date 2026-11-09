# Settings

The Settings page holds business decisions that apply to the **whole system**, such as when the business day
ends. Each setting has a default, and you only need to type a value to change it.

![The Settings page](images/settings.png)

## Before you start

- Only **administrators** can open this page. It's in the left menu under **Administration**.
- A change affects everyone and every loan at once. Agree it with the business before you save.

## What's on the page

Each row is one setting:

- **Setting**: its name, with an explanation underneath.
- **Value**: the value in use if it's been changed. When it's blank, the default is shown greyed out in the box.
- **Default**: the value used when nothing is typed. It shows **(in use)** when the setting is on its default.

Today there's one setting:

| Setting | Default | What it does |
|---------|---------|--------------|
| **Business day cutoff** | 00:00 | When the business day ends, as a 24-hour time in the business time zone |
| **SCRA check: days after payoff** | 365 | How many days after a loan is paid off its borrower is still sent to the Department of Defense in a SCRA check. Borrowers with an active loan are always sent |
| **SCRA check: records per file** | 250000 | The most borrowers in one SCRA request file. More borrowers make more files |

## How to change a setting

1. In the left menu, under **Administration**, click **Settings**.
2. In the setting's **Value** box, type the new value. For **Business day cutoff**, use a 24-hour time such
   as **17:00** (5 p.m.).
3. Click **Save** on that row. You see *"Setting saved."*

Each row has its own **Save** button. Saving one setting doesn't save what you typed in another row.

If the value isn't allowed, you see why, for example *"Enter a 24-hour time like 17:00."*, and nothing is saved.

## How to go back to the default

1. Clear the setting's **Value** box so it's empty.
2. Click **Save** on that row.

The **Default** column then shows **(in use)** again.

## About the business day cutoff

- Each business day starts at the previous day's cutoff and ends at this time. Anything posted after the
  cutoff counts for the **next** business day.
- **00:00** means midnight, so the business day is the calendar day.
- The **end-of-day job** runs just after the cutoff. It checks the day's balances and makes the
  **Cash / non-cash** report.
- A new cutoff is used from the next time the end-of-day job runs: the business day in progress ends at the
  new time.
- Interest charged by the nightly interest job counts for the business day in which that job ran.

## Good to know

- Every change to a setting is recorded in the audit history.
- The business time zone isn't on this page. Changing it would move every date at once, so it's set when the
  system is installed.
