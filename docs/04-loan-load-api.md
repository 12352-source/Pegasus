# 04 — Loan Load API

The originating system calls this API to send loans that have converted from scholarships. ✅ **We define
the contract and the originating system codes to it** (2026-11-02). Borrowers, cosigners and references
arrive inside each loan, so a loan and its people are saved together or not at all.

## Endpoint

`POST /api/v1/loan-loads`

- **Authentication** ✅ (Q-21): an API key in the `X-Api-Key` header. Each calling system gets its own key,
  created by a developer with `dotnet run --project src/Sls.Api -- --create-api-key "<system name>" --agency <CODE>`.
  The key is shown once; only a one-way hash of it is stored (table `ApiClient`). A key can be switched off at any
  time. Missing or unknown key → `401`.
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
| `paymentTerm` | | ✅ (Q-88) Optional. Left out, or either field left out, the system makes it up (see [Payment terms](#payment-terms-q-88)) |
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
- **Payment terms** ✅ (Q-88), below.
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
