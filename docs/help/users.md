# Users

The Users page is where administrators decide **who can use Pegasus** and **what each person can see and change**.
Access is set field by field: for each field, a user has **N** (no access), **I** (inquiry, view only) or
**U** (update).

![The Users page with a user's field permissions open](images/users.png)

## Before you start

- Only **administrators** can open this page. It's in the left menu under **Administration**.
- A person needs a user here before they can sign in. Anyone else who signs in sees *"You don't have access
  yet"* and is asked to contact an administrator.
- It's quickest to set permissions with a **permission template**. See the **Permission templates** guide.

## How to add a user

1. In the left menu, under **Administration**, click **Users**.
2. Under **Add a user**, type the **Sign-in name**. This must match the name the person signs in with:
   - On the test site, use their Windows name, such as **US\jsmith**.
   - With Nelnet sign-in, use their Nelnet sign-in name, such as **jsmith@nelnet.net**.
3. Type the **Display name**, such as *Jane Smith*. If you leave it blank, the sign-in name is used.
4. Tick **Administrator** only if they should manage users, templates and settings.
5. Click **Add user**. You see *"Added Jane Smith."* and the new user opens on the right.

A new user starts with **no access to any field**, so they can sign in but see nothing yet. Give them
permissions next (see below).

If the sign-in name is already used, you see *"... is already a user."* The sign-in name can't be changed later.

## How to give a user permissions

1. In the **People with access** table, click the user's name.
2. Under **Field permissions**, choose a **Template** and click **Apply template**. The grid below fills in
   with the template's settings, and you see *"Template applied to the grid. Select Save permissions to keep
   it."*
3. Adjust single fields if you need to (see below).
4. Click **Save permissions**. You see *"Permissions saved. They take effect within a minute."*

Nothing changes for the user until you click **Save permissions**. Applying a template **replaces** the whole
grid; it doesn't add to what was there.

## How to change single fields

The grid is grouped by page (for example **Loans page**). Under each page, every kind of record is a row you
can click to open, such as **Loan** or **Loan Party**. Next to each one you see a count like **U 3 · I 5 · N 12**.

1. Click the record name to open its fields.
2. For each field, pick **N**, **I** or **U**.
3. To set every field of that record at once, use the buttons on the **Set every field to** row.
4. Click **Save permissions**.

Each record also has two special rows:

- **Add new records**: **U** lets the user add new records of that kind.
- **Delete records**: **U** lets the user delete them.

Some choices are greyed out (*"Not available for this field"*). Those fields can never be changed by staff, for
example balances, which only change through payments and nightly jobs. **Set every field to U** gives those
fields the most they can have instead.

## How to change a user's name, or turn off their access

1. Click the user's name in the **People with access** table.
2. Change the **Display name**, untick **Active** to stop them signing in, or tick or untick **Administrator**.
3. Click **Save user**. You see *"User saved."*

An inactive user keeps their permissions, so ticking **Active** again restores their access as it was.

## Good to know

- **You can't change your own permissions.** When you open yourself, the grid is view only and the page says
  *"You can't change your own permissions. Another administrator has to."* You also can't untick your own
  **Active** or **Administrator** box. Ask another administrator.
- **Being an administrator doesn't give access to fields.** Administrators need field permissions like
  everyone else to use the other pages.
- A page appears in a user's left menu only when they can see at least one of its fields.
- **New fields and pages start hidden for everyone.** When Pegasus gets a new page or field, it appears on the
  grid as **N** for every user and template until an administrator grants it.
- Permission changes reach a user's open session within a minute.
- Even with **I**, Social Security, driver license and bank account numbers are shown masked. The user has to
  click **Reveal** to see them, and each reveal is logged.
- Pegasus checks permissions again every time something is saved, so a user can never save a field they don't
  have **U** on.
- Every change on this page, including each permission, is recorded in the audit history.
