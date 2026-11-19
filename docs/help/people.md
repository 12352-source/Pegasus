# People

The People page holds everyone on a loan: borrowers, cosigners and references. Each person has an **account
number** and one record, however many loans they're on. Here you keep their name, identification, addresses and
phones up to date, record identity theft claims, and write notes.

![The People page with a person open on the Details tab](images/people.png)

## Before you start

- You need to see at least one People field for the page to be in the menu. What you can change depends on your
  permissions: boxes you can only view are greyed out, and fields you have no access to are hidden.
- To add or delete addresses and phones you need **Add new records** or **Delete records** for them. To add notes
  you need **Person Note › Add new records**; to read notes you need at least **I** on **Person Note › Note Text**.
- People are not added on this page. They are added with their loan, on the **Loan Entry** page or by the
  agency's loan file.

## How to find a person

1. In the left menu, open **Servicing** and click **People**.
2. Under **Find a person**, fill in one or more of **Account number**, **Last name**, **First name**, **SSN** and
   **Date of birth**. Names match from the start, so "Smi" finds "Smith".
3. For **SSN**, type the last 4 digits, or all 9.
4. Click **Search**, then click the account number in the results. While a person is open beside the list, the
   account number is shown after the name and the date of birth is left out, so the list fits.

If only one person matches, they open straight away. At most 200 people are listed; if you see **Showing the
first 200**, search more narrowly. The SSN and date of birth boxes only show if you can see those fields.

## How to change a person's details

1. Open the person. The **Details** tab shows their name, **Date of birth** and **Email**.
2. Change what you need. Fields marked **\*** are required.
3. Click **Save**. You see **Saved.** To start again instead, click **Undo changes**.

The **Account number** can't be changed.

## How to change an SSN or driver license number

1. On the **Details** tab, under **Identification**, find **SSN** or **Driver license**. The number is masked.
2. To see it, click **Reveal** (this is recorded in the history).
3. To replace it, type the new number in the box next to it. To take it off the record, tick **Remove it**.
4. For a driver license, make sure **License state** is filled in (2 capital letters, such as TX).
5. Click **Save**.

## How to record an identity theft claim

1. On the **Details** tab, under **Identity theft**, set **Status** to **Claimed**.
2. Check **Claimed on** (it starts as today).
3. When the claim is decided, change **Status** to **Confirmed** or **Not upheld** and check **Decided on**.
   **Decided by** is filled in with your name when you save.
4. Click **Save**.
5. Go to the **Loans** tab, tick **Identity theft affects it** for each loan the claim covers, and click
   **Save identity theft loans**.
6. Put the details of the claim in a note.

While a claim is **Claimed** or **Confirmed**, a warning shows next to the person's name here and on the Loans page.

## The Department of Defense SCRA check

If the borrower was in a SCRA check, the **Details** tab shows the latest answer under **Department of Defense
SCRA check**: **Military**, **No record of service**, **Unknown** or **Error**, with the check number and the date
asked about. For **Military** it also shows the active duty dates, any future call-up and DMDC's certificate ID.
This doesn't start the SCRA benefit: that starts when the servicemember asks. See the **SCRA Checks** guide.

## How to add or change an address or phone

1. Open the **Addresses** tab and click **Add an address**, or the **Phones** tab and click **Add a phone**.
2. Fill in the boxes. For a US address, **State / province** must be a 2-letter state code and **ZIP / postal
   code** must be 12345 or 12345-6789. **Country** is 2 capital letters, such as US.
3. Type phone numbers in international form: **+** then the digits, for example **+15125550100**.
4. Tick **Primary** if this is the one to use.
5. Click **Add**. To change an existing one, edit it and click **Save**; to remove it, click **Delete**.

Marking one address or phone **Primary** unmarks the person's other one. If an address has bad mail returned,
set **Returned mail** and **Returned on**.

## How to add a note

1. Open the **Notes** tab.
2. Type the note in **New note** (up to 4,000 characters; the counter shows how many you've used).
3. Optionally pick the loan it's about in **About a loan**. Leave **No particular loan** if it's general.
4. Click **Add note**. You see **Note added.**

Notes are listed newest first, with who wrote them. A note tied to a loan also shows on that loan's **Notes** tab
on the Loans page.

## Good to know

- **Notes are permanent.** They can't be changed or deleted. To correct one, add a new note.
- Don't type full SSNs, license or bank account numbers into a note.
- **Account … already has this SSN. The same person can't have two accounts.** means the SSN belongs to
  another person on file, whose account number is shown. Check you have the right person.
- **No addresses. Letters can't be sent until there's one.** means the person has no address on file yet.
- The **Loans** tab lists every loan the person is on and their role: Borrower (B), Cosigner (C) or Reference (R).
  Click a loan number to open it on the Loans page.
- The **History** tab shows changes to the person, their addresses and their phones, and every time someone
  clicked **Reveal**.
