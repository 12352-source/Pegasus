# Email Server Settings

Pegasus sends its emails, such as late-payment reminders, through **one mail server for every lender**. This page
holds that server's address, login and password, and the address the emails come from. It also has a button to
send a test email.

![The Email Server Settings page](images/email-server.png)

## Before you start

- Only **administrators** can open this page. It's in the left menu under **Administration**, as **Email server**.
- Get these from whoever runs the mail server: its **address**, its **port**, whether it needs a **secure connection**,
  and the **login** and **password** if it needs one.
- Know which **From address** the emails should come from. Replies go there too, unless you give a **Reply-to
  address**.

## How to set up the server

1. In the left menu, under **Administration**, click **Email server**.
2. Fill in **Server address** and **Port** (587 is usual). Leave **Use a secure connection (TLS)** ticked unless the
   server's owner says otherwise.
3. Type the **Login** and **Password** if the server needs them.
4. Fill in the **From address**, and if you like a **From name** (what the reader sees as the sender) and a **Reply-to
   address**.
5. Leave **Sending is on** ticked, then click **Save**. You see *"Email server settings saved."*

The boxes marked with a star are required.

## How the password is kept

- The password can be **typed but never shown again**. After you save, the box says *"A password is saved. Type to
  replace it."* It is never written to a log, and it is stored encrypted.
- To **change** it, type the new one and click **Save**. To **remove** it, tick **Remove the saved password** and
  click **Save**.
- **In test and production the password is kept in a password vault**, not in the database. Then leave the Password
  box empty and type the **Password name in the password vault** instead, for example *SMTP_PASSWORD*. The people
  who set up the site put the real password in the vault under that name. A password saved on this page is used first.

## How to send a test email

1. Click **Save** first if you changed anything. The test uses the settings that are saved.
2. Under **Send a test email**, type your own email address and click **Send test email**.
3. You see *"A test email was sent to …"* and the message arrives. If it can't be sent you see why, for example that the
   server couldn't be reached.

## Good to know

- Pegasus can't send emails until this page is filled in and **Sending is on** is ticked. With it turned off,
  an email step on a late schedule fails and is tried again the next night.
- **From address** and **Reply-to address** must be real email addresses, like *name@example.com*.
- Every change to this page is recorded in the **Control record updates** report. The password itself is never shown
  there; only that it was changed.
- If two people save at the same time, the second sees *"Someone else changed these settings."* Reload the page and
  try again.
