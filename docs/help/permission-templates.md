# Permission templates

A permission template is a named set of field permissions for a kind of job, such as *Call Center Rep* or
*Payment Processor*. Instead of setting every field one at a time for each new user, you apply a template on the
**Users** page and then adjust a few fields if needed.

![The Permission templates page with a template open](images/permission-templates.png)

## Before you start

- Only **administrators** can open this page. It's in the left menu under **Administration**.
- Each field gets **N** (no access), **I** (inquiry, view only) or **U** (update), the same as on the **Users**
  page. See the **Users** guide for how the grid works.

## How to make a new template

1. In the left menu, under **Administration**, click **Permission templates**.
2. Click **New template**.
3. Type a **Name**, such as *Call Center Rep*. Each template needs its own name.
4. Optionally type a **Description**, such as who the template is for.
5. In the grid, set the fields this kind of user needs (see below).
6. Click **Save template**. You see *"Template saved."* and it appears in the **Templates** list.

## How to set the template's fields

The grid is grouped by page (for example **Payments page**). Under each page, every kind of record is a row you
can click to open, such as **Payment**. Next to each one you see a count like **U 3 · I 5 · N 12**.

1. Click the record name to open its fields.
2. For each field, pick **N**, **I** or **U**.
3. To set every field of that record at once, use the buttons on the **Set every field to** row.

Each record also has **Add new records** and **Delete records** rows. **U** on them lets the user add or delete
records of that kind.

Greyed-out choices (*"Not available for this field"*) are fields that staff can never change, such as balances.
**Set every field to U** gives those fields the most they can have instead.

## How to change a template

1. Click the template's name in the **Templates** list.
2. Change the **Name**, **Description** or any field in the grid.
3. Click **Save template**. You see *"Template saved."*

## How to give a user a template

Templates are applied on the **Users** page:

1. Open the user, choose the **Template** and click **Apply template**.
2. Adjust single fields if you need to, then click **Save permissions**.

## Good to know

- **Applying a template copies it.** Changing a template later **doesn't change** users who already had it
  applied. To pass a change on, open each user, apply the template again and save.
- Applying a template **replaces** the user's whole grid, including fields you set by hand. Nothing is kept
  until you click **Save permissions**, so if you applied the wrong one, just open the user again.
- The user's own permissions always decide what they can do. The template is only a starting point.
- If the name is blank you see *"Enter a template name."* If another template has the same name you see
  *"A template named ... already exists."*
- Templates can't be deleted on this page.
- **New fields and pages start as N.** When Pegasus gets a new page or field, it appears as **N** in every
  template until you set it.
- Every change to a template is recorded in the audit history.
