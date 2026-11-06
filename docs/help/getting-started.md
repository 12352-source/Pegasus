# Getting started

Pegasus is the website staff use to service scholarship loans: people, loans, payment terms, payments and bills.
This guide covers what works the same on every page: signing in, the menu, help, permissions and history.

![The Pegasus Home page with the left menu](images/getting-started.png)

## Before you start

- You need a Pegasus user account. An administrator adds you on the **Users** page and gives you permissions,
  usually by applying a permission template for your job.
- If you see **You don't have access yet**, you're signed in but your account isn't set up in Pegasus, or it has
  been turned off. Ask a Pegasus administrator to add you.

## How to sign in

1. Open the Pegasus web address in your browser.
2. Sign in with your Nelnet account if asked. On the test copy, your Windows sign-in is used and there is
   nothing to type.

Your name shows in the top bar. When you sign in with your Nelnet account, a **Sign out** link is next to it.

## How to find a page

1. Use the menu on the left. **Home** is always there.
2. Below it are the pages you have access to, for example **People**, **Loans**, **Payment Terms** and
   **Payments**. Reports are under a **Reports** heading.
3. Administrators also see an **Administration** heading with **Users**, **Permission templates**, **Settings** and **API clients**.

A page appears in the menu only if you can see at least one of its fields. If a page you need is missing, ask an
administrator. The **Home** page lists every page and marks the ones you can't open with **— no access**.

## How to get help on a page

- **Field help:** many fields and column headings have a **?** next to their name. Point at it (or move to the
  field with the keyboard) to see what the field is, what's allowed and what it's checked against. Press **Esc**
  to close the bubble. A field without help text shows no **?**.
- **Page guides:** open **Help** in the menu, or click **How to use this page** on a page, to read that page's
  guide. Click **Download PDF** on a guide to save or print it. On the **Help** page, **Download all guides as one
  PDF** makes a single handbook with every guide.

## How to read and change a record

1. Search for the record, then click its number in the results. If only one record matches, it opens by itself.
2. The record opens in tabs, such as **Details**, **Notes** and **History**. Click a tab, or use the Left and
   Right arrow keys.
3. Change the boxes you're allowed to change, then click **Save**.
4. To throw away changes you haven't saved, click **Undo changes**.

If something is wrong, nothing is saved and a red message says what to fix. When there are several problems,
they are listed under **Not saved. Please fix the following:**.

## How to see the full SSN, driver license or bank account number

1. Find the masked value, for example **\*\*\*-\*\*-6789**.
2. Click **Reveal**. The full value shows until you click **Hide** or open another record.

Every reveal is recorded in the history, with your name and the time. The full value is never put back into a box.
To change it, type a new value in the box next to it (if you're allowed), or tick **Remove it**, then save.

## How to see who changed a record

1. Open the record and click the **History** tab.
2. Each line shows **When (UTC)**, **Who**, **What**, the **Field**, and its value **Before** and **After**.

The newest change is at the top. Times on this tab are in UTC, not local time. You see only the fields you have
access to.

## Good to know

- **Permissions are set field by field.** For each field you have one of three levels:
  - **N** (none): the field is hidden.
  - **I** (inquiry): you can see it, but its box is greyed out (view only).
  - **U** (update): you can change it.
  
  Two extra rows decide whether you can **Add new records** and **Delete records**. Buttons you can't use, such
  as **Save**, **Add** or **Delete**, are not shown.
- Hiding a field on the page is only a convenience. Pegasus checks your permissions again on every save. If you
  try to change something you can't, the save is refused with **You don't have permission to: …**
- When an administrator changes your permissions, the change reaches you within about a minute. Reload the page
  if a button you expect is still missing.
- Some fields can never be changed by anyone, for example account numbers, loan numbers, balances and due dates.
  They change only through payments, reversals and the nightly jobs.
- **Someone else changed this record while you were editing it. Reload it, then make your change again.**
  means another person saved the same record after you opened it. Your change was not saved, so theirs isn't
  overwritten. Open the record again and redo your change.
- Never type a full SSN, driver license or bank account number into a note.
