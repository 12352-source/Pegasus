# 04 — Loan Load API

> **Handing this to another team?** Give them [api/integration-guide.md](api/integration-guide.md) and
> [api/pegasus-openapi.json](api/pegasus-openapi.json) instead: a standalone version written for outside programmers.
> For a screen where a signed-in borrower sees their serviced loans, also give them [api/borrower-view-guide.md](api/borrower-view-guide.md).
> **When the API changes, update this spec first, then the guide, then re-export the OpenAPI file** (run `Sls.Api` in
> Development and save `/swagger/v1/swagger.json`).

The originating system calls this API to send loans that have converted from scholarships. ✅ **We define
the contract and the originating system codes to it** (2026-11-02). Borrowers, cosigners and references
arrive inside each loan, so a loan and its people are saved together or not at all.

## Endpoint

`POST /api/v1/loan-loads`

- **Authentication** ✅ (Q-21): an API key in the `X-Api-Key` header. Each calling system gets its own key,
  created by a developer with `dotnet run --project src/Sls.Api -- --create-api-key "<system name>" --agency <CODE>`.
  The key is shown once; only a one-way hash of it is stored (table `ApiClient`). A key can be switched off at any
  time. Missing or unknown key → `401`. A key whose **load loans** switch is off → `403` (see
  [Account access](#account-access--q-101-r-49--r-53-built-2026-11-06)).
- **Source agency** ✅ (R-29): each key belongs to one agency. Every loan it loads records that agency; the file
  doesn't say it.
- **Batch:** one request carries 1–500 loans.
- **New loans only** ✅ (Q-15). Each loan carries `sourceLoanId`. If a loan with that ID is already loaded for the same agency,
  it's reported as `DUPLICATE`, with the loan and account numbers it was given, and nothing changes. So the
  originating system can safely resend a batch after a timeout.
- **Each loan stands alone:** each loan is checked and saved in its own transaction. One bad loan doesn't
  reject the rest of the batch.
- Records the load creates are stamped as the **SYSTEM** user (user 1). The batch log records which API
  client sent them.

## Request (example)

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
        "firstName": "Maria", "middleInitial": "L", "lastName": "Garcia", "generationCode": null,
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

### Fields

Dates are `YYYY-MM-DD`. Amounts are JSON numbers with at most 2 decimals; rates are percents with at most 6
(`5.125` = 5.125%). Codes are the values listed in [02-data-model.md](02-data-model.md).

| Field | Required | Rules |
|-------|----------|-------|
| `batchId` | ✔ | Up to 50 characters. The sender's own label for the batch; may repeat on a retry |
| `sourceLoanId` | ✔ | Up to 50 characters. The loan's ID on the originating system |
| `sourceAccountNumber` | | ✅ (R-31) Up to 50 characters. The account number the originating system uses for this loan. If sent, no other loan from the same agency can have it: a loan that repeats one is rejected (a resend of the *same* loan is still a `DUPLICATE`, because `sourceLoanId` is checked first) |
| `lenderCode`, `loanTypeCode` | ✔ | Must exist, and the program must belong to that lender |
| `loanOpenDate`, `interestStartDate` | ✔ | |
| `originalPrincipalAmount`, `principalBalance` | ✔ | More than 0 |
| `academicPeriodStart`, `academicPeriodEnd` | | ✅ (R-122, built 2026-11-30) Optional **month and year** the grant or scholarship starts and ends, as `yyyy-MM` (for example `2025-09`). **Required when the loan program says so** (its *Loans need an academic period* setting); where it isn't, you can leave both out. The end can't be before the start. Kept as the first day of each month |
| `paymentTerm` | | ✅ (Q-88) Optional. Left out, or either field left out, the system makes it up (see [Payment terms](#payment-terms-q-88)) |
| `repaymentTriggerDate` | | ✅ (R-77, Q-131 a; built 2026-11-18) Optional date. For a program that **loads deferred** only: the day repayment starts, which must be after `interestStartDate`. Left out, it is the load date plus the program's default deferment months; if the program has none, the loan is refused. Ignored (no warning) for other programs |
| `paymentTerm.expectedPaymentAmount` | | At least the program's minimum payment |
| `paymentTerm.numberOfPayments` | | 1 to the program's maximum term |
| `borrower` | ✔ | A person (below) |
| `cosigner` | | A person, or null. Can't be the same person as the borrower |
| `references` | | 0–3 people |

**A person:**

| Field | Required | Rules |
|-------|----------|-------|
| `firstName`, `lastName` | ✔ | Up to 50 characters |
| `middleInitial` | | 1 character |
| `generationCode` | | 1 character (Metro 2: `J` Jr, `S` Sr, `2`–`9` II–IX) |
| `dateOfBirth` | | Not in the future |
| `ssn` | Borrower and cosigner ⚠ | 9 digits, no dashes. Optional for references |
| `driverLicense` | | `number` up to 30 characters and a 2-letter `state` |
| `email` | | Up to 254 characters, must look like an email address |
| `addresses` | | Each: `type` (`MAILING`, `PERMANENT`, `OTHER`), `countryCode` (2 letters, default `US`), `line1`–`line3`, `city`, `stateProvince`, `postalCode`. US: line 1, city, a US state code and a ZIP (`12345` or `12345-6789`). Non-US: line 1 and city. The first one is the primary address |
| `phones` | | Each: `number` in international form (`+` then 8–15 digits, e.g. `+15125550100`) and `type` (`M`, `H`, `W`). The first one is the primary phone |

⚠ *Assumed, to confirm with the business:* an SSN is required for the borrower and cosigner, because people
are matched by SSN and credit reporting needs it. References without an SSN are always added as new people.

## Response

`200 OK` whenever the batch itself was readable, even if every loan was rejected:

```json
{
  "batchId": "ORIG-2026-10-30-001",
  "received": 1, "loaded": 1, "duplicates": 0, "rejected": 0,
  "results": [
    { "sourceLoanId": "SCH-000123", "status": "LOADED",
      "loanNumber": "00000018",
      "borrowerAccountNumber": "0000000018",
      "errors": [],
      "warnings": [
        { "field": "loans[0].paymentTerm.expectedPaymentAmount",
          "message": "didn't pay off the loan in 120 payments, so it was raised to 133.34" }
      ],
      "paymentTerm": { "expectedPaymentAmount": 133.34, "numberOfPayments": 120, "firstPaymentDueDate": "2026-12-01" } }
  ]
}
```

- `status` is one of `LOADED`, `DUPLICATE` or `REJECTED`. `DUPLICATE` results carry the numbers the loan was
  given the first time.
- ✅ (Q-88) `warnings` lists anything the system changed or wants the sender to know (made-up or raised
  terms, terms that pay off early). A loaded loan's result carries the `paymentTerm` it was actually given.
- Rejected loans list each problem as `{ "field": "loans[0].borrower.ssn", "message": "must be 9 digits" }`.
  Messages never repeat the value that was sent.
- `400` means the batch couldn't be read at all (not JSON, a wrong type such as text in an amount, no
  `batchId`, or not 1–500 loans). Nothing was loaded.
- `401` means the API key is missing, unknown or switched off.

## What the system fills in

- **Numbers.** The originating system doesn't send loan numbers or account numbers. This system assigns
  them and sends them back, so the originating system can store them if it wants to.
- **Status** `ACTIVE`, with the status date = `loanOpenDate`.
- **Interest rate** ✅ (Q-58): the loan program decides it; the sender doesn't send a rate. The loan copies
  the program's rate type, and either its fixed rate or its rate schedule plus that schedule's rate on the
  interest start date. The loan keeps these even if the program changes later. A loan is rejected if its
  program has no rate set up, if the schedule has no rate for the interest start date, or if the rate is 0%
  and the program doesn't allow that.
- **Due date.** `NextPaymentDueDate` starts at interest start date + the program's `DaysToFirstPayment`. If
  that falls on the 29th, 30th or 31st, it moves to the 1st of the next month. Its day becomes the loan's
  `PaymentDueDay`. The payment term's first payment due date is the same date, effective from the interest
  start date.
- **Deferred programs** ✅ (R-76, 2026-11-16): when the program loads **deferred** (`LoadsIntoDefermentTypeCode` is set, 2026-11-18; it replaced the yes/no `LoadsDeferred`), the loan
  is saved with status `DEFERRED`, **no payment term**, **no `NextPaymentDueDate`**, and no repayment disclosure
  is queued. Any `paymentTerm` sent is ignored with a warning. Interest starts accruing on the interest start
  date as usual. ⚠ Whether the sender also sends the **repayment trigger date**, as an optional
  `repaymentTriggerDate`, is Q-131. ⚠ (business, 2026-11-18) The sender is **GrantPro**, and a loan **may arrive in a grace status with the date repayment begins**: whether that is a status field, a program rule or the same trigger date is Q-140 (resolved 2026-11-18: grace is a deferment, so the loan loads as `DEFERRED`; the date is the R-77 trigger date, Q-131). Whether one load carries a whole year's disbursements, or each disbursement comes separately, is Q-148 (b).
- **Payment terms** ✅ (Q-88), below. (Not for a deferred loan, above.)
- **Balances** of interest, fees and amounts past due start at 0.
- **Person matching** ✅ (Q-12, Q-99): if a person with the same SSN already exists, the existing person is linked
  to the new loan and nothing about them changes. Otherwise a new person is added with a new account number.
  The match only counts if the **first and last name** agree (ignoring capitals, spaces, hyphens, apostrophes
  and periods; middle initial and generation don't matter) **or the date of birth** agrees. If neither does,
  the loan is rejected with `{ "field": "loans[0].borrower.ssn", "message": "doesn't match the person on file
  with this SSN: the name and date of birth are different. Check the SSN, or contact servicing" }` (or the
  cosigner's or a reference's `ssn`). This catches a mistyped SSN before the loan joins a stranger's account.
  The reply doesn't say whether a person already existed, so a sender can't use it to test SSNs.
- **Billing** ✅ (Q-13): every loan starts on paper billing (`P`). The sender doesn't send bank details; borrowers
  sign up for ACH later in this system, which is when the lender's ACH rate discount starts.
- SSN and driver license numbers are encrypted before they're saved.

## Payment terms ✅ (Q-88)

Every loan's terms must pay it off (see the payoff check in [02](02-data-model.md#payment-schedule-and-payoff-check-q-88)):
each payment made on its due date, from the principal balance on the interest start date, at the program's
rate. The first payment is due on the interest start date + the program's `DaysToFirstPayment` (set on the
Loan Programs page).

| Sent | What the loan gets | Warning |
|------|--------------------|---------|
| Terms that pay off | As sent | Only if they pay off early: after how many payments |
| Terms that don't pay off | The same number of payments, with the payment **raised** to the lowest amount (to the cent) that pays off | Yes, with the new payment |
| No `numberOfPayments` | The program's maximum term | Yes |
| No `expectedPaymentAmount` (or no `paymentTerm`) | The lowest payment (to the cent) that pays off in that many payments, but at least the program's minimum. If the minimum is more, the minimum, and the number of payments it takes | Yes |

Values that are sent but out of the program's limits (a payment below the minimum, more payments than the
maximum) are still errors: the loan is rejected.

## Keying loans in on the website ✅ (Q-80, R-30)

The **Loan Entry** page sends loans through this same load, so everything above applies unchanged. The
differences:

- The staff member picks the **agency** from the active API clients; the batch is logged against that client.
- Records are stamped with the **staff member** who keyed them, not SYSTEM, and so is the batch log row
  (`LoanLoadBatch.CreatedByUserId`). A batch created by SYSTEM came through the API; any other user keyed it.
- It needs *Loan Load Batch › Add new records* (`_Create`). That one permission covers adding everything a
  load adds (the loan, its parties, new people with their addresses and phones, the payment term), but only
  through this page: it doesn't let them add loans or people anywhere else.
- The batch label is the staff member's own (default `SCREEN-<date>-<time>`).

## Batch log and logging

Every request that gets past sign-in saves a **LoanLoadBatch** row (who sent it, when, and the counts) and a
**LoanLoadResult** row per loan (status, the loan it created or matched, and the problems). Operations staff
use these to see what arrived and what was rejected.

The API never logs or stores SSN, driver license or bank account values outside their encrypted columns.

## Account access ✅ (Q-101, R-49 – R-53, built 2026-11-06)

For a **borrower web portal** or the **agency's own system**: read a loan and its payoff, change a person's
contact details, and change ACH. Same `X-Api-Key` header. Each key has switches, which an administrator sets on
the **API Clients** page (guide: [docs/help/api-clients.md](help/api-clients.md)) or a developer sets from the
command line:

```powershell
dotnet run --project src/Sls.Api -- --set-api-access "Borrower portal" --view on --contact on --ach on --load off
```

**Identity theft** ✅ (Q-102): while a person's claim is `CLAIMED` or `CONFIRMED`, every change is refused: their
contact details, and ACH on any loan they're on. The `400` says only *"changes to this account can't be made online
right now; the borrower should call us"*, so the claim isn't revealed. Reading still works.

A new key may only load loans until switches are turned on. A key without the switch for a route gets `403`.
A key only ever reaches **loans its own agency sent** and the people on them; anything else is `404`, whether
it exists or not. Refused requests get `400` with the same `{ "errors": [{ "field", "message" }] }` shape as
the loan load, and nothing is saved. Changes are audited as the key's own user ("API: <key name>").

| Route | Switch | What it does |
|-------|--------|--------------|
| `GET /api/v1/loans/{loanNumber}` | view | A loan, worked out as of today (below) |
| `GET /api/v1/loans?sourceLoanId=...` | view | The same, found by the agency's own loan ID |
| `GET /api/v1/people/{accountNumber}` | view | A person's name, email, primary address, phones, and which of the agency's loans they're on (role B/C/R) |
| `PATCH /api/v1/people/{accountNumber}/contact` | contact | Change email, primary address and/or phones |
| `POST /api/v1/loans/{loanNumber}/ach` | ACH | Sign up for ACH, or change the bank account |
| `POST /api/v1/loans/{loanNumber}/ach/stop` | ACH | Stop ACH: back to paper bills |

### Loan reply (view only)

`asOfDate` (today, business time zone), `loanStatus`, `rateType`, `interestRate` (today's rate after any ACH
discount), `principalBalance`, `interestOwed` (through yesterday, to the cent), `lateFeesOwed`,
**`payoffAmount`** (principal + interest owed + late fees, plus any returned-payment and skip-tracing fees still owed, which the reply doesn't itemize: what a payment today must be to pay it off),
**`dailyInterest`** (one more day's interest, to the cent: a payoff on a later day is about payoff + days × this),
**`nextPaymentDueDate`**, `scheduledPaymentAmount`, `daysPastDue`, `amountPastDue`, `dateLastPaid`,
`paymentMethod` (`ACH` / `PAPER`), `achRoutingNumber` and `achAccount` (last 4 only, e.g. `•••• 9012`),
`inBillingGroup` (true when the loan is billed together with other active loans of the borrower; a loan alone in its group is false, Q-106), `people`, and **`recentPayments`**: the last 10, newest first, each with its effective date,
total, principal / interest / late fee split, source (`A` ACH, `C` check, `O` other) and `isReversed`.

The payoff is a figure for information, not a promised quote: Pegasus doesn't hold it for a later date.
*`daysPastDue` and `amountPastDue` are brought up to date by the nightly delinquency job (built 2026-11-18), so they show last night's position.*
`loanStatus` is `ACTIVE`, `PAIDOFF`, `CLOSED` or `DEFERRED`. For a borrower screen that merges Pegasus loans with the sender's own grants, see
[api/borrower-view-guide.md](api/borrower-view-guide.md).

### Contact change

```json
{
  "email": "pat@example.com",
  "mailingAddress": { "line1": "9 Ninth Ave", "city": "Dallas", "stateProvince": "TX", "postalCode": "75201" },
  "phones": [ { "number": "+15125550199", "type": "M" }, { "number": "+15125550100", "type": "H" } ]
}
```

Leave a part out to keep it. Saved at once. The same checks as the loan load apply.
- **email** can be changed but not removed. When it changes, a notice is queued to the **old** address
  (`EmailChangeNotice`), sent once the email sender is built (Phase 7).
- **mailingAddress** replaces the person's primary address (where letters and bills go). Its old values stay in
  the audit history. A different address clears the returned-mail code.
- **phones** replaces all the person's phones: 1 to 3, no repeats, the first is the primary one.
- Name, SSN, date of birth and driver license can't be changed through the API.
- Any person on one of the agency's loans can be changed: borrower, cosigner or reference.

### ACH

```json
{
  "routingNumber": "021000021",
  "accountNumber": "123456789012",
  "consent": { "agreedAtUtc": "2026-11-06T15:04:05Z", "ipAddress": "203.0.113.7", "agreementVersion": "ACH-2026-11" }
}
```

- The **consent** is required: when the borrower agreed (UTC, not in the future), their IP address, and which
  version of the caller's ACH agreement text they accepted (optional when stopping). Pegasus keeps it as a
  `LoanAchAuthorization` with entry class `WEB` (Q-73). *The agreement text itself, and NACHA's WEB rules
  (account validation before the first debit), are the caller's to meet; Compliance to confirm (Q-73).*
- The first sign-up takes the lender's ACH discount off the rate; a new bank account doesn't take it twice;
  stopping puts it back (Q-13), exactly as on the Loans page.
- Refused: a loan that isn't `ACTIVE`, and a loan **billed together with the borrower's other loans** in a **billing group** (Q-96, Q-106: staff change the group's ACH on
  the Billing Groups page). Stopping a loan that isn't on ACH is refused.
- The reply is the loan, as for `GET`.
