# Variable Rates

A rate schedule is the list of interest rates a variable-rate loan program uses, each with the dates it
applies. Variable-rate loans are charged interest each day at the schedule's rate for that day (less any ACH
discount), so this page is where you record a rate change.

![The Variable Rates page with a rate schedule open](images/variable-rates.png)

## Before you start

- You need to see at least one **Variable Rate Schedule** or **Variable Rate Entry** field to open the page.
  Fields set to **N** are hidden, fields set to **I** are shown but locked, and fields set to **U** can be
  changed.
- To add a schedule you need **Variable Rate Schedule › Add new records**; to delete one, **Variable Rate
  Schedule › Delete records**. Adding and removing rate lines needs **Add new records** and **Delete records**
  under **Variable Rate Entry**. Ask an administrator if a button is missing.
- Once a schedule is set up, choose it on a variable-rate program on the **Loan Programs** page.

## How to find a schedule

1. In the left menu, open **Controls** and click **Variable Rates**.
2. Under **Find a rate schedule**, type part of the **Label** and click **Search**.
3. Click the label in the list to open it.

The list shows each schedule's **Current rate** (the rate of the line with no end date), how many **Entries**
it has, and how many **Loans** use it.

## How to add a schedule

1. Click **New schedule**.
2. Type a **Label** that says what the rate is, for example *SOFR 30-day + 2%*.
3. Under **Rates**, click **Add an entry**. Fill in the **Start date** and the **Annual rate (%)**, for example
   5.125. Leave the **End date** blank if this rate has no end yet.
4. Add more entries if you need earlier rates too.
5. Click **Add schedule**. You see *"Rate schedule added."*

After it's saved, the **Schedule ID** box shows the ID that variable-rate loans in the loan file refer to.
Give it to whoever sends the loan files if they ask for it.

## How to change the rate going forward

1. Open the schedule.
2. In the current line (the one with no end date), type the **End date**: the last day the old rate applies.
3. Click **Add an entry**. The new line starts the day after that end date and copies the old rate.
4. Type the new **Annual rate (%)**. Leave its **End date** blank.
5. Click **Save**. You see *"Rate schedule saved."*

Both changes are saved together, so there's never a gap between the old and new rate.

## How to fix or remove a line

1. Open the schedule and change the dates or rate in the line, or click **Remove** next to it.
2. Click **Save**. Nothing changes until you save. Click **Undo changes** to throw your changes away.

## How to delete a schedule

1. Open the schedule and click **Delete**, then **Yes, delete**. All its rates are deleted with it.

You can't delete a schedule that is still used:
- *"Loans use this rate schedule, so it can't be deleted."*
- *"A loan program uses this rate schedule, so it can't be deleted."*

## Good to know

- **Lines must run back to back**, with no gaps or overlaps. Each line starts the day after the previous one
  ends, and only the last line can be left without an end date. While the dates are wrong, the page shows
  *"These dates need fixing before you can save:"* with what's wrong, for example:
  - *"The entry starting 2026-01-01 has no end date, so it overlaps the entry starting 2026-07-01."*
  - *"No rate from 2026-07-01 to 2026-07-14. Each entry must start the day after the previous one ends."*
  - *"The entry starting ... ends before it starts."* or *"... has a negative rate."*
- **Loans need a rate for every day.** A loan can only be loaded if the schedule has a rate on its interest
  start date, and the nightly interest can't be charged for a day the schedule doesn't cover. Keep the last
  line open-ended unless you're adding the next rate at the same time.
- **Changes reach existing loans.** Unlike a fixed rate, which each loan copies when it's loaded, a variable
  loan uses whatever rate the schedule shows for each day. A day that's already been charged keeps the rate
  it was charged at, even if you change the schedule later.
- Each label can only be used once: *"A rate schedule labelled ... already exists."*
- The **History** tab shows who changed the schedule and its rates, and when.
