# Lenders

The Lenders page holds each lender's name, address, phones and ACH bank details, plus the settings Pegasus needs
to report its loans to the credit bureaus (Metro 2), build its ACH debit files (NACHA) and print its monthly
bills. Every loan program, and so every loan, belongs to one lender.

![The Lenders page with a lender open on the Details tab](images/lenders.png)

## Before you start

- You need to see at least one **Lender** field to open the page. Fields set to **N** are hidden, fields set to
  **I** are shown but locked, and fields set to **U** can be changed.
- To add a lender you need **Lender › Add new records**. To delete one you need **Lender › Delete records**.
  Ask an administrator if a button is missing.
- To pick a bill template on the **Billing** tab, the template must already be uploaded
  on the **Bill and Letter Templates** page (under **Correspondence Templates** in the menu).

## How to find a lender

1. In the left menu, open **Controls** and click **Lenders**.
2. Under **Find a lender**, type part of the **Code or name** and click **Search**.
3. Click the lender's code in the list to open it. Click the **Code** or **Name** column heading to sort.

The **Programs** column shows how many loan programs the lender has.

## How to add a lender

1. Click **New lender**.
2. On the **Details** tab, type the **Lender code** and **Name**. Check the **Country** (2 letters, for
   example US).
3. Fill in the address, phones and ACH details you have. You can also fill in the **Metro 2**, **NACHA** and
   **Billing** tabs now, or come back later.
4. Click **Add lender**. You see *"Lender added."* Click **Cancel** instead to throw the new lender away.

Choose the lender code carefully: it **can't be changed once the lender is added**, because loan files refer
to it. It can only have letters, digits, - and _ (no spaces), and must not already be used.

## How to change a lender

1. Open the lender and go to the tab you need: **Details**, **Metro 2**, **NACHA** or **Billing**.
2. Make your changes, then click **Save**. You see *"Lender saved."*
3. To throw away changes you haven't saved, click **Undo changes**.

The **History** tab shows who changed what, and when.

## How to enter or replace the lender's ACH account number

1. Open the lender. On the **Details** tab, under **ACH**, the **ACH account number** shows only its last four
   digits (or *"None on file"*).
2. Type the new number in the box (4 to 17 digits). To take the number off instead, tick **Remove it**.
3. Click **Save**.

The **ACH rate discount (%)** is how much the interest rate drops for borrowers who pay by ACH. Type 0.25 for
0.25%, or 0 for no discount.

## How to set up credit reporting (Metro 2 tab)

1. Open the lender and click the **Metro 2** tab.
2. Under **Bureau program IDs**, type the ID each bureau gave the lender (**Equifax**, **Experian**,
   **TransUnion**, **Innovis**).
3. Under **Header record**, fill in the **Identification number**, **Reporter phone** (10 digits, no
   punctuation) and **Program date**. **Reporter name** and **Reporter address** can be left blank to use the
   lender's own name and address.
4. Click **Save**.

These fields are only required once one of the lender's loan programs reports to the credit bureaus. Then the
tab says so, and the lender can't be saved without the identification number, reporter phone, program date and
at least one bureau program ID.

## How to set up ACH debit files (NACHA tab)

1. Open the lender and click the **NACHA** tab. Get these details from the lender's bank.
2. Under **Banks (file header)**, fill in **Immediate destination** (the receiving bank's 9-digit routing
   number), **Destination name**, **Immediate origin** and **Origin name**.
3. Under **Company (batch header)**, fill in **Originating DFI ID** (8 digits), **Company name**, **Company
   ID** and **Entry description** (this shows on the borrower's bank statement). **Discretionary data** is
   optional. Choose the **Service class** and **Entry class**.
4. Under **File options**, tick **Balanced file** or **Send prenotes** if the bank asks for them, and set the
   **Prenote wait (banking days)**.
5. Click **Save**.

Everything except discretionary data is needed before the lender's first ACH file. Letters are saved as
capitals.

## How to set up bills (Billing tab)

1. Open the lender and click the **Billing** tab.
2. Under **Payment mailing address**, type where borrowers mail their payments.
3. Under **On the bill**, type the **Website** and the **Bill reference code** (the *Reference / Routing Code*
   box on the bill, such as a lockbox code), and choose the **Bill template**.
4. Click **Save**.

A lender gets **no bills** until it has a payment mailing address and a bill template. The **repayment
disclosure template** is not set here: each **loan program** picks its own (see the **Loan Programs** and
**Repayment Disclosures** guides), because programs of one lender can need different disclosure wording. The customer service phone printed on bills and
disclosures is the **Borrower call center phone** on the Details tab. The disclosure prints the lender's
address from the Details tab as the creditor's address (or the payment mailing address if that's blank).

## How to delete a lender

1. Open the lender and click **Delete**, then **Yes, delete** (or **No** to keep it).

You can only delete a lender that has **no loan programs and no loans**. Otherwise you see *"This lender has
loan programs or loans, so it can't be deleted."*

## Good to know

- If a save is refused, the page shows *"Not saved. Please fix the following:"* and a list. Common ones:
  - *"ACH routing number isn't a valid 9-digit ABA routing number."* The number fails the bank check digit.
  - *"Country code must be 2 capital letters, e.g. US."* (or the same for the payment address).
  - *"Website must be a full https:// address, e.g. https://www.example.org."*
  - *"Enter line 1 of the payment mailing address."* or *"Enter the payment mailing address's city."* You
    filled in part of the payment address.
  - *"... can only have letters, digits, spaces and & - . , / ( ) '."* NACHA fields allow only these.
- **Balanced file** adds an offsetting credit to the lender's own account. It needs **Service class** set to
  **200 Mixed**, and the ACH routing and account numbers filled in on the Details tab.
- **Prenote wait** must be 3 to 30 banking days. A prenote is a $0 test debit sent before a borrower's first
  real one. With **Send prenotes** ticked, the nightly job puts a prenote in the next ACH file after a borrower
  signs up or changes their bank details, and does not debit the account until the wait is over. A bill whose
  debit date falls before the wait ends is **not debited** (the next bill is), so the borrower may need to pay
  that one another way. If the bank returns the prenote, the borrower is taken off ACH and the return appears on
  **ACH exceptions**.
- **Entry class** depends on how borrowers authorize debits: **PPD** signed form, **WEB** online, **TEL** by
  phone.
- The **Program revision date** can't be before the **Program date**.
