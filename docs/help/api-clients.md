# API Clients

Other systems talk to Pegasus through its API: an agency's loan system sends new loans, and a borrower web
portal can show a loan's payoff and let borrowers change their contact details or sign up for ACH. Each system
gets its own **API key**. The API Clients page lists the keys, says what each one may do, and adds or switches
off keys.

![The API Clients page](images/api-clients.png)

## Before you start

- Only **administrators** can open this page. It's in the left menu under **Administration**.
- Each key belongs to **one agency**, and only ever reaches the loans that agency sent and the people on them.
  Asking for anything else gets "not found", whether it exists or not.
- Agree with the business, and the other system's team, what a key should be allowed to do before you tick it.

## What's on the page

Each row is one key:

- **Name**: what the key is for, for example *TXHEF borrower portal*.
- **Agency**: the agency code it belongs to. It's copied onto every loan the key sends.
- **Key starts**: the first few characters, so you can tell keys apart. Pegasus never shows a whole key again.
- **Last used**: when the other system last called with it.
- Four boxes for what the key may do:

| Box | What the other system can do |
|-----|------------------------------|
| **Load loans** | Send new loans |
| **View accounts** | See a loan's rate, payoff, next payment due and last 10 payments, and the people on it |
| **Update contact** | Change a person's email, mailing address and phones |
| **Change ACH** | Sign a loan up for ACH, change its bank account, or stop ACH, with the borrower's online consent |

A switched-off key is shown greyed out at the bottom. It can't be used again.

## How to add a key

1. In the left menu, under **Administration**, click **API clients**.
2. Under **Add a key**, type a **Name** and the **Agency code** (letters and digits, for example **TXHEF**).
3. Click **Add key**.
4. The new key appears at the top of the page. **Copy it now**: it's shown only this once. Give it to the other
   system's team in a safe way, not in a plain email.
5. Click **I've copied it**.

A new key may only **load loans**. To let it do more, follow the next steps.

## How to change what a key may do

1. Tick or untick the boxes on the key's row.
2. Click **Save** on that row. You see what the key may now do.

Each row has its own **Save** button. The change takes effect on the key's next call.

## How to switch a key off

Switch a key off when the other system no longer needs it, or if the key may have been seen by someone it
shouldn't have.

1. Click **Switch off…** on the key's row.
2. Click **Yes, switch it off**, or **Keep it** to change your mind.

Calls with that key are refused straight away. A switched-off key can't be switched back on: add a new key and
give that to the other system instead.

## Good to know

- Changes the other system makes (a new email, an ACH sign-up) are saved straight away and show in the record's
  history under the key's name, for example *API: TXHEF borrower portal*.
- When the other system changes someone's email, Pegasus also sends a notice to the **old** address, so the
  borrower finds out if they didn't make the change. *(The notices are sent once Pegasus can send email.)*
- While a person has an identity theft claim that's **claimed** or **confirmed**, the other system can't change
  their contact details or ACH. Staff can still make changes on the website.
- Loans billed together with the borrower's other loans (in a billing group with other active loans) change ACH on
  the **Billing Groups** page, not through a key. A loan alone in its group changes its own.
- Every change on this page is recorded in the audit history.
