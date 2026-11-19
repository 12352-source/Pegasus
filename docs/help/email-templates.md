# Email Templates

An email template is the wording of an email that a loan program's late schedule sends, such as a reminder when a payment is 10
days late. It is plain text: a **subject** and the **text**, with **merge fields** in braces that Pegasus fills in for each
person, such as `{FirstName}` or `{AmountPastDue}`.

![The Email templates page](images/email-templates.png)

## Before you start

- You need to see the **Correspondence Template** fields to open the page. In the left menu it is under **Controls** as **Email Templates**.
- To add a template you need **Correspondence Template › Add new records**. To change one you need **Subject** and **Body**
  set to **U**. To switch one on or off you need **Is Active** set to **U**.
- Know the wording. Pegasus sends exactly what you type, so have it checked by whoever approves your borrower letters.
- The mail server must be set up on the **Email server** page (an administrator does that), or no email can be sent.

## How to add an email template

1. In the left menu, open **Controls** and click **Email Templates**.
2. Under **Add an email template**, type a **Template code** (1 to 20 letters, digits, - or _; saved in capitals) that isn't already in the list.
3. Optionally type a **Description**, such as *First late reminder*.
4. Type the **Subject** and the **Text**. Use merge fields from the list under **Merge fields you can use**.
5. The email must include `{AccountNumber}`, `{LoanNumber}` and `{RoleCode}`, in the subject or the text, so the person can tell which loan it is about.
6. Click **Add template**. You see *"Email template … added."*

If you type a field name that isn't on the list, for example `{FirstNmae}`, you see *"Unknown merge field: {FirstNmae}."* and nothing is saved.

## How to change a template

1. Click **Edit** on its row. Its code can't be changed.
2. Change the **Subject** or **Text** and click **Save changes**. Its **Version** goes up by 1 when the wording changes.

Emails already sent are not changed.

## How to use a template

On the **Loan Programs** page, open the program's **Late schedule** tab, add a step with the action **Send email** and choose the
template. Each night, for every loan that reaches that step, Pegasus emails the **borrower and the cosigner**, each with their own
account number and role code (B or C). Someone with no email address on file is skipped, and the reason is recorded.

## Good to know

- **Switch off** stops a template being used; a step that uses it can't send until you switch it on again.
- A failed send is tried once more the next night. If it fails again it stays failed.
- A person who has an open identity theft claim covering the loan isn't emailed.
- The **Used by** column shows which programs' late schedules use the template.
