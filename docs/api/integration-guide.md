# Pegasus API: Integration Guide

For programmers building the other side of the data exchange with **Pegasus**, Nelnet's scholarship loan servicing
system. It covers everything you need to send loans to Pegasus, and to read and change accounts from a borrower
portal or from your own system. You don't need access to Pegasus's code or database.

A machine-readable description of every route is in [pegasus-openapi.json](pegasus-openapi.json) (OpenAPI 3). You
can import it into Postman or Swagger Editor, or use it to generate a client. This guide is the more complete
source: it explains the rules, the order of events, and what to do when something goes wrong.

**Building a screen where a signed-in borrower sees their loans** (for example a grant system showing earlier years' loans that Pegasus now services)? Read
[borrower-view-guide.md](borrower-view-guide.md) too: it walks through that one use, step by step.

---

## 1. What the two systems do

```
  Your system (originating system, or borrower portal)               Pegasus
  ----------------------------------------------------               -------
  Scholarship converts to a loan ──── POST /loan-loads ──────────►  Checks it, saves it, assigns
                                  ◄── loan number + account number   a loan number and account number
                                                                     Then SERVICES the loan: interest,
  Borrower views balance/payoff ──── GET  /loans/{loanNumber} ───►   payments, bills, letters
  Borrower changes email/address ─── PATCH /people/.../contact ──►
  Borrower signs up for ACH ──────── POST /loans/{n}/ach ────────►
```

- **Pegasus is the system of record** for a loan once it's loaded: balances, interest, payments, payment terms,
  fees, bills and letters. Your system sends the loan once, and after that **reads** Pegasus for current figures.
  Don't keep your own running balance.
- Pegasus does **not** originate loans or convert scholarships. Your system does that first.
- Pegasus assigns a **loan number** (for example `00000018`) and gives each person an **account number** (for
  example `0000000018`). Both come back in the load reply. Store them: they are how you look the loan up later.

## 2. Getting access

| You need | How you get it |
|----------|----------------|
| **Base URL** for test and production | From Nelnet. *(Not final yet; see section 9.)* The examples below use `https://<pegasus-host>`. |
| **API key** | An administrator at Nelnet creates one for your system. It's shown **once**, so copy it and keep it secret. Nelnet stores only a one-way fingerprint, so a lost key can't be recovered: you get a new one. |
| **Agency code** | Your key belongs to one *agency* (your system's code). Pegasus records it on every loan you load, and it limits what you can see (below). |
| **Lender codes and loan type codes** | From Nelnet. Every loan names the lender and the loan program (loan type) it belongs to. These are set up in Pegasus first; they decide the interest rate, minimum payment and maximum term. |

Each key has four on/off **switches**. Ask for only what your system needs:

| Switch | Lets the key |
|--------|--------------|
| Load loans | `POST /api/v1/loan-loads` |
| View accounts | `GET` a loan or a person |
| Update contact details | `PATCH` a person's email, address and phones |
| Change ACH | sign a loan up for ACH, change its bank account, or stop ACH |

**Your key can only reach loans your own agency sent, and the people on them.** Anything else returns `404`, the
same as a loan that doesn't exist. You can't read or change another agency's data.

## 3. Conventions that apply everywhere

- **HTTPS only.** Send the key in the **`X-Api-Key`** header on every request:
  `X-Api-Key: <your key>`. Never put it in a URL, and never log it.
- **JSON** in and out (`Content-Type: application/json`). Property names are **camelCase**.
- **Dates** are `YYYY-MM-DD` (for example `2026-11-01`). **Date-times** are ISO 8601 in UTC with a `Z`
  (`2026-11-06T15:04:05Z`).
- **Money** is a JSON **number** with at most 2 decimal places (`132.50`). Never send a string, and never round-trip it
  through a floating-point type that could turn `0.10` into `0.1000000001`: use a decimal type.
- **Rates** are percents: `5.125` means 5.125%.
- **Codes** (single letters or short words) are listed in section 7.
- **Unknown properties** in a request are ignored. A **wrong type** (text in an amount, for example) makes
  the whole request a `400`.
- **Never log or store** SSNs, driver license numbers or bank account numbers on your side beyond what you must.
  Pegasus never returns a full SSN, driver license or bank account number: you only get the last 4 digits of a
  bank account.

### Status codes

| Code | Meaning |
|------|---------|
| `200` | The request was understood. **For a loan load, check each loan's `status`**: a `200` can include rejected loans. |
| `400` | The request couldn't be used and **nothing was saved**. The body lists what to fix (below). |
| `401` | The key is missing, unknown, or switched off. |
| `403` | The key is valid but doesn't have the switch for this route. |
| `404` | That loan or person doesn't exist, **or isn't one of your agency's**. The two look the same on purpose. |
| `5xx` | A fault on Pegasus's side. See "Retrying" below. |

`401`, `403` and `404` have no body.

### Error body (`400`)

```json
{
  "errors": [
    { "field": "loans[0].borrower.ssn", "message": "must be 9 digits, with no dashes or spaces" },
    { "field": "mailingAddress.postalCode", "message": "must be a ZIP code: 12345 or 12345-6789" }
  ]
}
```

`field` says where the problem is (it is empty when the problem is the request as a whole). `message` is meant to
be readable and **never repeats the value you sent**. Treat `message` as text for people, not something to match in
code: match on the HTTP status and, if you must, on `field`.

### Retrying

- `5xx`, a timeout, or no reply: **it is safe to resend a loan load.** Pegasus recognizes a loan it already has
  (same `sourceLoanId` for your agency) and answers `DUPLICATE` with the numbers it was given the first time. Nothing
  is changed or loaded twice.
- A **`PATCH`** (contact) can be resent safely: it sets values, it doesn't add to them.
- **ACH sign-up and stop**: if you got no reply, first **`GET` the loan** and look at `paymentMethod` before
  resending, so you don't record the borrower's consent twice.
- Don't retry a `400`: fix the request. Don't hammer a `401` or `403`.
- Pegasus doesn't enforce a request-rate limit today, but please keep to a polite pace. Don't poll.

---

## 4. Loading loans: `POST /api/v1/loan-loads`

Send **1 to 500 loans** per request, each with its borrower, optional cosigner and up to three references. **Each loan
is checked and saved on its own**: one bad loan doesn't stop the others, and a loan and its people are saved
together or not at all.

*Needs the "Load loans" switch.*

### Example request

```json
{
  "batchId": "ORIG-2026-10-30-001",
  "loans": [
    {
      "sourceLoanId": "SCH-000123",
      "sourceAccountNumber": "TX-88812",
      "lenderCode": "THECB",
      "loanTypeCode": "THSCH",
      "loanOpenDate": "2026-10-15",
      "originalPrincipalAmount": 12500.00,
      "principalBalance": 12500.00,
      "interestStartDate": "2026-11-01",
      "paymentTerm": { "expectedPaymentAmount": 132.50, "numberOfPayments": 120 },
      "borrower": {
        "firstName": "Maria", "middleInitial": "L", "lastName": "Garcia",
        "dateOfBirth": "2001-04-17",
        "ssn": "123456789",
        "driverLicense": { "number": "G1234567", "state": "TX" },
        "email": "maria@example.com",
        "addresses": [
          { "type": "MAILING", "countryCode": "US", "line1": "100 Main St", "line2": "Apt 4",
            "city": "Austin", "stateProvince": "TX", "postalCode": "78701" }
        ],
        "phones": [ { "number": "+15125550100", "type": "M" } ]
      },
      "cosigner": null,
      "references": [
        { "firstName": "Ana", "lastName": "Lopez",
          "addresses": [ { "type": "MAILING", "countryCode": "US", "line1": "9 Oak Ave", "city": "Dallas",
                           "stateProvince": "TX", "postalCode": "75201" } ],
          "phones": [ { "number": "+12145550123", "type": "H" } ] }
      ]
    }
  ]
}
```

```bash
curl -X POST https://<pegasus-host>/api/v1/loan-loads \
     -H "X-Api-Key: $PEGASUS_KEY" -H "Content-Type: application/json" \
     --data @batch.json
```

### The loan

| Field | Required | Rules |
|-------|:--------:|-------|
| `batchId` | yes | Your own label for the batch, up to 50 characters. It may repeat on a retry. |
| `sourceLoanId` | yes | Your ID for this loan, up to 50 characters. **Must be unique within your agency.** It is how Pegasus recognizes a resend. |
| `sourceAccountNumber` | no | Up to 50 characters. The account number your system uses for the loan. If you send it, no other loan from your agency may use the same one. |
| `lenderCode` | yes | A lender code Nelnet gave you (up to 10 characters). Must exist. |
| `loanTypeCode` | yes | A loan program code (up to 10 characters). Must exist **and belong to that lender**. |
| `loanOpenDate` | yes | The date the loan opened. |
| `interestStartDate` | yes | The date interest starts. |
| `originalPrincipalAmount` | yes | More than 0, at most 2 decimals. |
| `principalBalance` | yes | More than 0, at most 2 decimals. The balance today. |
| `academicPeriodStart`, `academicPeriodEnd` | no | The month and year the grant or scholarship starts and ends, as `yyyy-MM` (for example `2025-09`). Required only for a loan program that asks for it; the end can't be before the start. |
| `paymentTerm` | no | See "Payment terms" below. Leave it out and Pegasus makes one up. |
| `paymentTerm.expectedPaymentAmount` | no | At least the program's minimum payment. |
| `paymentTerm.numberOfPayments` | no | From 1 up to the program's maximum term. |
| `borrower` | yes | A person (below). |
| `cosigner` | no | A person, or `null`. Can't be the same person as the borrower. |
| `references` | no | 0 to 3 people. |

**What you do *not* send:** the interest rate (the loan program decides it), bank or ACH details (every loan starts on
paper billing; the borrower signs up for ACH later), a loan status (every loan starts `ACTIVE`), balances other than
principal, and loan or account numbers (Pegasus assigns them).

### A person (borrower, cosigner or reference)

| Field | Required | Rules |
|-------|:--------:|-------|
| `firstName`, `lastName` | yes | Up to 50 characters each. |
| `middleInitial` | no | 1 character. |
| `generationCode` | no | 1 character: `J` Jr, `S` Sr, `2` to `9` for II to IX. |
| `dateOfBirth` | no | Not in the future. |
| `ssn` | borrower and cosigner: **yes**; reference: no | Exactly 9 digits, no dashes or spaces. |
| `driverLicense` | no | `number` (up to 30 characters) and `state` (2 capital letters). Send both or neither. |
| `email` | no | Up to 254 characters, must look like an email address. |
| `addresses` | no | List of addresses (below). The **first one is the primary address**. |
| `phones` | no | List of phones (below). The **first one is the primary phone**. |

**An address:** `type` (`MAILING`, `PERMANENT` or `OTHER`; default `MAILING`), `countryCode` (2 capital letters, default
`US`), `line1` (required, up to 100), `line2`, `line3` (up to 100), `city` (required, up to 60), `stateProvince`,
`postalCode`.
- **US addresses:** `stateProvince` must be a 2-letter state code (the 50 states, DC, territories and the military codes
  AA, AE, AP) and `postalCode` must be `12345` or `12345-6789`.
- **Other countries:** `stateProvince` (up to 60) and `postalCode` (up to 20) are optional.

**A phone:** `number` in international form: `+` then 8 to 15 digits, no spaces (`+15125550100`); `type` is `M` mobile,
`H` home or `W` work (default `M`).

### How people are matched

If a person with the **same SSN** is already in Pegasus (from another loan), Pegasus links the new loan to that person
and **changes nothing about them**: it does not update their address or phone. Otherwise it adds a new person with a
new account number.

An SSN match only counts when the **first and last name agree** (capitals, spaces, hyphens, apostrophes and periods
are ignored) **or the date of birth agrees**. If neither does, **that loan is rejected** with an error on the `ssn`
field, asking you to check the SSN. This stops a mistyped SSN from putting a loan on a stranger's account. The reply
never says whether a person already existed.

### Payment terms

Every loan's payment terms must pay the loan off. Pegasus checks that by playing every payment forward at the loan's
rate. What you get depends on what you send:

| You send | The loan gets | Warning in the reply |
|----------|---------------|----------------------|
| Terms that pay it off | Exactly what you sent | Only if it pays off early (after how many payments) |
| Terms that **don't** pay it off | The same number of payments, with the payment **raised** to the lowest amount (to the cent) that does | Yes, with the new payment |
| No `numberOfPayments` | The program's maximum term | Yes |
| No `expectedPaymentAmount`, or no `paymentTerm` at all | The lowest payment that pays off in that many payments, but at least the program's minimum | Yes |

Values you send that break the program's limits (a payment below the minimum, or more payments than the maximum) are
**errors**: the loan is rejected, not adjusted.

### What Pegasus fills in

- **Interest rate:** from the loan program (fixed rate, or a variable-rate schedule's rate on the interest start
  date). The loan keeps that rate even if the program changes later. A loan is rejected if its program has no rate set
  up yet.
- **First payment due date:** the interest start date plus the program's "days to first payment". If that lands on the
  29th, 30th or 31st it moves to the 1st of the next month. The loan's due day is that date's day (always 1 to 28).
- **Status** `ACTIVE`, **billing** on paper, and interest, fees and past-due amounts all at 0.
- Loans are given to a **billing group** automatically. You don't need to do anything for this.

### The reply

`200 OK` whenever the request could be read, **even if every loan was rejected**:

```json
{
  "batchId": "ORIG-2026-10-30-001",
  "received": 1, "loaded": 1, "duplicates": 0, "rejected": 0,
  "results": [
    {
      "sourceLoanId": "SCH-000123",
      "status": "LOADED",
      "loanNumber": "00000018",
      "borrowerAccountNumber": "0000000018",
      "errors": [],
      "warnings": [
        { "field": "loans[0].paymentTerm.expectedPaymentAmount",
          "message": "didn't pay off the loan in 120 payments, so it was raised to 133.34" }
      ],
      "paymentTerm": { "expectedPaymentAmount": 133.34, "numberOfPayments": 120, "firstPaymentDueDate": "2026-12-01" }
    }
  ]
}
```

Go through `results` one by one. `status` is one of:

| `status` | What it means | What to do |
|----------|---------------|------------|
| `LOADED` | Saved. | **Store `loanNumber` and `borrowerAccountNumber`.** Read `warnings` and `paymentTerm`: that's the schedule the loan was actually given, which may differ from what you sent. |
| `DUPLICATE` | A loan with this `sourceLoanId` was already loaded for your agency. Nothing changed. | Treat as success. The numbers are the ones it got the first time. |
| `REJECTED` | Not saved. `errors` lists each problem as `{ "field", "message" }`. | Fix the data and resend **just that loan**. Other loans in the batch were not affected. |

A `400` instead of a `200` means the **whole request** was unusable (not JSON, a wrong type, no `batchId`, or not 1 to 500
loans). Nothing was loaded.

---

## 5. Reading and changing accounts

For a borrower portal, or your own system. Each route needs its switch (section 2). `{loanNumber}` is the number
Pegasus gave in the load reply; `{accountNumber}` is a person's.

| Route | Switch | What it does |
|-------|--------|--------------|
| `GET /api/v1/loans/{loanNumber}` | View | A loan, worked out as of today |
| `GET /api/v1/loans?sourceLoanId=SCH-000123` | View | The same loan, found by **your** ID for it |
| `GET /api/v1/people/{accountNumber}` | View | A person's contact details and their loans |
| `PATCH /api/v1/people/{accountNumber}/contact` | Contact | Change email, mailing address and/or phones |
| `POST /api/v1/loans/{loanNumber}/ach` | ACH | Sign up for ACH, or change the bank account |
| `POST /api/v1/loans/{loanNumber}/ach/stop` | ACH | Stop ACH: back to paper bills |

### 5.1 Get a loan

`GET /api/v1/loans/00000018` returns the loan **as of today** (US Central business date):

```json
{
  "loanNumber": "00000018",
  "sourceLoanId": "SCH-000123",
  "sourceAccountNumber": "TX-88812",
  "lenderCode": "THECB",
  "loanTypeCode": "THSCH",
  "loanStatus": "ACTIVE",
  "loanOpenDate": "2026-10-15",
  "originalPrincipalAmount": 12500.00,
  "asOfDate": "2026-11-10",
  "rateType": "F",
  "interestRate": 5.125,
  "principalBalance": 12500.00,
  "interestOwed": 17.55,
  "lateFeesOwed": 0.00,
  "payoffAmount": 12517.55,
  "dailyInterest": 1.76,
  "nextPaymentDueDate": "2026-12-01",
  "scheduledPaymentAmount": 133.34,
  "daysPastDue": 0,
  "amountPastDue": 0.00,
  "dateLastPaid": null,
  "paymentMethod": "PAPER",
  "achRoutingNumber": null,
  "achAccount": null,
  "inBillingGroup": false,
  "people": [
    { "accountNumber": "0000000018", "role": "B", "sequence": 1, "firstName": "Maria", "lastName": "Garcia" }
  ],
  "recentPayments": [
    { "effectiveDate": "2026-11-02", "totalAmount": 133.34, "principalAmount": 116.00, "interestAmount": 17.34,
      "lateFeeAmount": 0.00, "source": "C", "isReversed": false }
  ]
}
```

*(Values are an example. Yours will differ.)*

| Field | Meaning |
|-------|---------|
| `asOfDate` | The business date every money figure is worked out for: today in US Central time. |
| `loanStatus` | `ACTIVE`, `PAIDOFF`, `CLOSED` or `DEFERRED` (repayment is on hold: a deferment, or a loan not yet in repayment). |
| `rateType` | `F` fixed or `V` variable. |
| `interestRate` | **Today's** annual rate in percent, after any ACH discount. |
| `principalBalance` | Principal still owed. |
| `interestOwed` | Interest owed through **yesterday**, to the cent. |
| `lateFeesOwed` | Late fees still unpaid. |
| **`payoffAmount`** | **What a payment made today must be to pay the loan off:** principal + interest owed + late fees, **plus any returned-payment and skip-tracing fees still owed** (those two aren't listed separately in the reply, so don't add the parts up yourself: show `payoffAmount`). |
| **`dailyInterest`** | One more day's interest, to the cent. A payoff on a later day is about `payoffAmount + days × dailyInterest`. |
| `nextPaymentDueDate`, `scheduledPaymentAmount` | The next due date and the payment due on it. |
| `daysPastDue`, `amountPastDue` | How late the loan is and how much is past due. Pegasus's **nightly delinquency job** brings them up to date, so they show **last night's** position, not this minute's. |
| `dateLastPaid` | Effective date of the most recent payment, or `null`. |
| `paymentMethod` | `ACH` or `PAPER`. |
| `achRoutingNumber`, `achAccount` | Present only on ACH. The account shows its **last 4 digits only**, like `•••• 9012`. |
| `inBillingGroup` | `true` when the loan is billed together with the borrower's other active loans. Those loans can't change ACH through the API (see 5.5). |
| `people` | Borrower (`B`), cosigner (`C`) and references (`R`), each with their account number. |
| `recentPayments` | The **last 10** payments, newest first, reversed ones included and marked `isReversed`. `source` is `A` ACH, `C` check, `O` other. Each payment is split into `principalAmount`, `interestAmount` and `lateFeeAmount`. |

**The payoff is for information, not a promised quote.** Pegasus doesn't hold a payoff figure for a chosen later date.
If your portal shows a payoff, label it "as of" `asOfDate`, and re-read before the borrower pays.

**How a payment is applied:** late fees first, then interest, then principal. If you show a payment's split, that is
the order behind it.

### 5.2 Get a person

`GET /api/v1/people/0000000018`:

```json
{
  "accountNumber": "0000000018",
  "firstName": "Maria", "middleInitial": "L", "lastName": "Garcia",
  "email": "maria@example.com",
  "mailingAddress": { "type": "MAILING", "countryCode": "US", "line1": "100 Main St", "line2": "Apt 4", "line3": null,
                      "city": "Austin", "stateProvince": "TX", "postalCode": "78701", "returnedMail": "NONE" },
  "phones": [ { "number": "+15125550100", "type": "M", "isPrimary": true } ],
  "loans": [ { "loanNumber": "00000018", "sourceLoanId": "SCH-000123", "role": "B", "loanStatus": "ACTIVE" } ]
}
```

`returnedMail` is `NONE`, `RETURNED` or `BAD` (mail to this address came back). `loans` lists only **your agency's**
loans for this person. The reply never contains an SSN, date of birth or driver license.

### 5.3 Change contact details

`PATCH /api/v1/people/0000000018/contact`. Send **only the parts to change**; a part you leave out stays as it is.
At least one part is required.

```json
{
  "email": "maria.new@example.com",
  "mailingAddress": { "line1": "9 Ninth Ave", "city": "Dallas", "stateProvince": "TX", "postalCode": "75201" },
  "phones": [ { "number": "+15125550199", "type": "M" }, { "number": "+15125550100", "type": "H" } ]
}
```

- **Saved at once.** The reply is the person, as in 5.2, with the new values.
- **`email`** can be changed but **not removed** (an empty string is an error). When it changes, Pegasus **queues a
  notice to the old address** for the borrower. *(Sending those emails isn't built yet; the notices wait in a queue.)*
- **`mailingAddress`** **replaces** the person's primary address (where letters and bills go). The same address rules as
  in section 4 apply. A different address clears the returned-mail flag.
- **`phones`** **replaces all** of the person's phones: 1 to 3, no repeats, and the first is the primary.
- **You can't change** name, SSN, date of birth or driver license this way.
- You can change **any person on one of your loans**: borrower, cosigner or reference.

### 5.4 Sign a loan up for ACH, or change its bank account

`POST /api/v1/loans/00000018/ach`

```json
{
  "routingNumber": "021000021",
  "accountNumber": "123456789012",
  "consent": {
    "agreedAtUtc": "2026-11-06T15:04:05Z",
    "ipAddress": "203.0.113.7",
    "agreementVersion": "ACH-2026-11"
  }
}
```

- `routingNumber`: 9 digits that pass the ABA check-digit test. (A made-up number that happens to pass the check can't
  be caught: confirming the account is real is up to you.)
- `accountNumber`: 4 to 17 digits.
- **`consent` is required.** It is the borrower's **online authorization**: when they agreed (UTC, not in the future),
  the IP address they agreed from (IPv4 or IPv6), and which version of **your** ACH agreement text they accepted (up to
  50 characters). Pegasus keeps it as a NACHA `WEB` authorization. **The agreement text itself, and meeting NACHA's
  rules for web authorizations, are your responsibility.**
- A loan **not yet on ACH** is signed up and the lender's **ACH rate discount** starts. A loan **already on ACH** just has
  its bank account replaced (the discount isn't taken twice).
- The reply is the loan, as in 5.1, with `paymentMethod: "ACH"` and a lower `interestRate` if there's a discount.

### 5.5 Stop ACH

`POST /api/v1/loans/00000018/ach/stop` puts the loan back on paper bills and puts back the ACH discount.

```json
{ "consent": { "agreedAtUtc": "2026-11-20T18:30:00Z", "ipAddress": "203.0.113.7" } }
```

The `consent` is required here too, but `agreementVersion` is optional. The reply is the loan, as in 5.1.

### When account changes are refused (`400`)

Contact and ACH changes are refused, with nothing saved, when:

- the request breaks a rule above (errors are listed by `field`);
- an ACH change is asked for a loan that **isn't `ACTIVE`**;
- the loan is **billed together with the borrower's other loans** (`inBillingGroup: true`). Nelnet staff change ACH for
  the whole group; or
- stopping ACH on a loan that **isn't on ACH**.

There is also a case where Pegasus **won't allow online changes to an account for reasons it doesn't give**. The reply is
a `400` whose only message is *"changes to this account can't be made online right now; the borrower should call
us."* **Show the borrower a neutral message and a phone number to call; don't try to explain why.** Reading the
account still works.

---

## 6. Suggested build order and test plan

1. **Connectivity:** `GET /health` needs no key and answers `200 Healthy` when Pegasus can reach its database (ask Nelnet
   whether it is reachable from your network). To test your key, `GET /api/v1/loans/00000000` with it: a `404` proves
   the key works, a `401` means it doesn't, and a `403` means it lacks the View switch.
2. **Load one loan** with the example above (using codes Nelnet gives you for the test system). Check the reply.
3. **Send the same batch again.** Every loan must come back `DUPLICATE` with the same numbers. This proves your retry path.
4. **Send a bad loan** (for example `"ssn": "12345"`). Check you handle `REJECTED` and display `errors`.
5. **Send a batch with two loans, one good and one bad.** Check the good one loaded.
6. **Read the loan back** and compare it with what you sent, especially `paymentTerm` (it may have been raised) and
   `interestRate` (set by the program).
7. **Change contact details**, then read the person back.
8. **Sign up for ACH**, read the loan, then **stop ACH**.
9. **Switch off** a switch on the test key and confirm you handle `403`.

Please use **test data only** (made-up people and SSNs) in the test system.

## 7. Code tables

| Where | Codes |
|-------|-------|
| `loanStatus` | `ACTIVE`, `PAIDOFF`, `CLOSED`, `DEFERRED` |
| `rateType` | `F` fixed, `V` variable |
| `paymentMethod` | `ACH`, `PAPER` |
| Person `role` | `B` borrower, `C` cosigner, `R` reference |
| Address `type` | `MAILING`, `PERMANENT`, `OTHER` |
| `returnedMail` | `NONE`, `RETURNED`, `BAD` |
| Phone `type` | `M` mobile, `H` home, `W` work |
| Payment `source` | `A` ACH, `C` check, `O` other |
| Load result `status` | `LOADED`, `DUPLICATE`, `REJECTED` |
| `generationCode` | `J` Jr, `S` Sr, `2` to `9` (II to IX) |

## 8. Security expectations

- Always use **HTTPS**, and treat the API key like a password: keep it in a secrets store, never in source code, a web
  page, or a mobile app. If it may have leaked, tell Nelnet and you'll get a new one; the old one is switched off.
- SSNs, driver license numbers and bank account numbers are **sensitive**. Send them only in the request body, never
  in a URL, and keep them out of your logs, analytics and error reports.
- A borrower-facing portal must **authenticate the borrower itself** before calling Pegasus for them. Pegasus trusts
  your key, not your users.
- Every change made through the API is recorded in Pegasus's history under **your key's own name**, so each change can
  be traced to your system.

## 9. Still to be confirmed with Nelnet

These aren't final, so check before you build around them:

- **Base URLs** for the test and production environments, and how the production key is issued.
- **Lender codes and loan type codes** for your agency, with the minimum payment, maximum term and rate each program has.
  For now Nelnet sends you this list by hand: the API has no route that lists them. Today any valid code is accepted
  for any key, as long as the loan type belongs to the lender you name. **Nelnet may later limit each key to specific
  lenders or loan programs**, so a load outside your list would be rejected: use only the codes you're given. A route that lists
  the programs your key may use is also being considered.
- **Limits and service levels:** there's no enforced rate limit and no agreed response-time commitment yet. Send a
  batch of up to 500 loans, but start smaller until you've measured how long a batch takes.
- **Change-of-email notices** to the old address are queued but not sent until the email sender is built.
- **ACH compliance:** Nelnet Compliance is still confirming the online-consent and account-validation requirements for
  web ACH sign-ups (NACHA `WEB` rules).

## 10. Support

Questions, or a request for a new key, a new switch, or a change to a loan program: contact the Pegasus team at
Nelnet. When you report a problem, include the `batchId` or loan number, the time (with time zone), and the HTTP
status. **Never send an API key, SSN or bank number by email.**

*Document version: 2026-11-24, matching the Pegasus API as built on that date (routes under `/api/v1`). Changed since 2026-11-10: `daysPastDue` and `amountPastDue` are now kept up to date nightly; `payoffAmount` includes returned-payment and skip-tracing fees; `loanStatus` can be `DEFERRED`.*
