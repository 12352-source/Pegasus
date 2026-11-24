# Pegasus API: Showing a borrower their serviced loans

For the programmers of **GrantPro** (or any other system that sends loans to Pegasus) who want a **signed-in borrower** to see their loans
that **Pegasus** is now servicing, next to the grants GrantPro still shows itself. It is a companion to the
[Integration Guide](integration-guide.md), which explains the whole API (loading loans, changing contact details, ACH). Read sections 2 and 3 of that guide
for the API key and the conventions (HTTPS, JSON, dates, money); this guide doesn't repeat them. Every route here is in the
[OpenAPI file](pegasus-openapi.json). You don't need access to Pegasus's code or database.

---

## 1. The picture

A student applies for a grant in GrantPro. **After the grant is paid to the school, GrantPro sends it to Pegasus** as a loan, and from then on **Pegasus is the
system of record** for that loan: balance, interest, payments, due dates. The grant stops being shown on GrantPro. A student who has had grants over several years
therefore has some loans in Pegasus and, perhaps, one current grant that only GrantPro knows about.

```
  Borrower signs in to GrantPro (GrantPro authenticates them)
        │
        ├── current grant(s) ─────────────── from GrantPro's own data
        │
        └── earlier years' loans ──┐
                                   ▼
        GrantPro's server  ──►  GET /api/v1/people/{accountNumber}     (who they are, which loans)
                           ──►  GET /api/v1/loans/{loanNumber}  ×N     (each loan, as of today)
                                   │
                                   ▼
                      Pegasus (answers only for loans GrantPro sent)
```

**Pegasus does not sign anyone in.** Your server calls Pegasus with your **API key**, and Pegasus trusts the key, not your users. You decide
*which* account number to ask about, and you must only ever ask about the borrower who is signed in (section 6).

## 2. What to keep when you send a loan

When you send a loan (`POST /api/v1/loan-loads`), each result in the reply carries two numbers Pegasus assigned. **Store both next to the grant**, as soon as
you get `LOADED` (or `DUPLICATE`, which returns the same numbers again):

```json
{ "sourceLoanId": "SCH-000123", "status": "LOADED",
  "loanNumber": "00000018",
  "borrowerAccountNumber": "0000000018" }
```

| Keep | Is | Why you need it |
|---|---|---|
| `sourceLoanId` | **your** ID for the grant, the one you sent | The key to match Pegasus's loans to your grants, and a way to find a loan if you lose its number (section 3.3) |
| `loanNumber` | the loan's number in Pegasus (`00000018`) | Reads one loan |
| `borrowerAccountNumber` | the **person's** number in Pegasus (`0000000018`) | Reads the borrower and **all** their loans at once |

**One borrower, one account number, for all their years.** Pegasus recognizes a person by their SSN, and only when the first and last name **or** the date of birth also
agree. When the same student's next year's grant is loaded, the reply gives the **same** `borrowerAccountNumber` and a **new** `loanNumber`. So keep one account number per
student, and one loan number per grant.

**A later load doesn't change the person.** When Pegasus links a new loan to a person it already has, it keeps the address, phone and email it holds and ignores the ones you
sent. If the student's contact details change in GrantPro, send them with `PATCH /api/v1/people/{accountNumber}/contact` (see the integration guide, 5.3), which needs the **Update contact details** switch.

## 3. Showing a borrower their loans

### 3.1 The normal path: two calls, then one per loan

1. **Authenticate the borrower** in GrantPro as you do today.
2. Look up the **account number you stored** for this borrower, from your own database, never from the request.
3. `GET /api/v1/people/{accountNumber}` with your `X-Api-Key`. The reply names the person and lists every loan of yours they're on:

```json
{
  "accountNumber": "0000000018",
  "firstName": "Maria", "middleInitial": "L", "lastName": "Garcia",
  "email": "maria@example.com",
  "mailingAddress": {
    "type": "MAILING", "countryCode": "US",
    "line1": "100 Main St", "line2": "Apt 4", "line3": null,
    "city": "Austin", "stateProvince": "TX", "postalCode": "78701", "returnedMail": "NONE"
  },
  "phones": [ { "number": "+15125550100", "type": "M", "isPrimary": true } ],
  "loans": [
    { "loanNumber": "00000018", "sourceLoanId": "SCH-000123", "role": "B", "loanStatus": "ACTIVE" },
    { "loanNumber": "00000031", "sourceLoanId": "SCH-000510", "role": "B", "loanStatus": "ACTIVE" },
    { "loanNumber": "00000007", "sourceLoanId": "SCH-000044", "role": "C", "loanStatus": "PAIDOFF" }
  ]
}
```

4. Choose which loans to show: those where `role` is `B` (section 6 explains why), then `GET /api/v1/loans/{loanNumber}` for each.
   Those calls are independent, so you can make them side by side, but keep it to a few at a time.
5. Show them with your own current grants. A grant that appears in **both** lists (its `sourceLoanId` is one of yours) is
   already a loan: show it **once**, from Pegasus.

### 3.2 What a loan reply holds

`GET /api/v1/loans/00000018` returns the loan **as of today** (US Central business date). An abridged example:

```json
{
  "loanNumber": "00000018", "sourceLoanId": "SCH-000123", "sourceAccountNumber": "TX-88812",
  "lenderCode": "THECB", "loanTypeCode": "THSCH", "loanStatus": "ACTIVE",
  "loanOpenDate": "2026-10-15", "originalPrincipalAmount": 12500.00, "asOfDate": "2026-11-10",
  "rateType": "F", "interestRate": 5.125,
  "principalBalance": 12500.00, "interestOwed": 17.55, "lateFeesOwed": 0.00,
  "payoffAmount": 12517.55, "dailyInterest": 1.76,
  "nextPaymentDueDate": "2026-12-01", "scheduledPaymentAmount": 133.34,
  "daysPastDue": 0, "amountPastDue": 0.00, "dateLastPaid": "2026-11-02",
  "paymentMethod": "ACH", "achRoutingNumber": "021000021", "achAccount": "•••• 9012",
  "inBillingGroup": false,
  "people": [
    { "accountNumber": "0000000018", "role": "B", "sequence": 1,
      "firstName": "Maria", "lastName": "Garcia" }
  ],
  "recentPayments": [
    { "effectiveDate": "2026-11-02", "totalAmount": 133.34, "principalAmount": 116.00,
      "interestAmount": 17.34, "lateFeeAmount": 0.00, "source": "A", "isReversed": false }
  ]
}
```

*(Values are an example.)* What to show, and what to be careful about:

| Show the borrower | From | Notes |
|---|---|---|
| Which loan | `loanTypeCode`, `loanOpenDate`, `originalPrincipalAmount` (and your own grant name, found by `sourceLoanId`) | `loanTypeCode` is a code Nelnet gives you; show your own friendly name for it |
| What they owe | `principalBalance`, `interestOwed`, `lateFeesOwed` | Money figures are **as of `asOfDate`**: label them so. |
| **Payoff** | **`payoffAmount`** | Show this number as given. **Don't add the parts up yourself**: the payoff can include **returned-payment and skip-tracing fees**, which the reply doesn't list separately yet, so principal + interest + late fees can be less. It is a figure for information, not a promised quote: after `asOfDate` it grows by about `dailyInterest` a day. Re-read before the borrower pays. |
| The rate | `interestRate` (percent) | Today's rate, after any ACH discount. `rateType` is `F` fixed or `V` variable. |
| Next payment | `nextPaymentDueDate`, `scheduledPaymentAmount` | `nextPaymentDueDate` can be empty (`null`), for example while repayment hasn't started: show a dash, not a date. |
| Behind? | `daysPastDue`, `amountPastDue` | Brought up to date **each night**, so they reflect last night's run. |
| How they pay | `paymentMethod` (`ACH` or `PAPER`), `achAccount` | A bank account is **only ever shown as its last 4 digits** (`•••• 9012`). |
| Recent payments | `recentPayments` | The **last 10**, newest first. Show `totalAmount` and the date. A payment with `isReversed: true` was undone (for example, returned by the bank): show it as such or leave it out of a "paid" total. `source` is `A` ACH, `C` check, `O` other. The split into principal, interest and late fee is for information; don't expect the three parts to always add up to the total. |
| Loan state | `loanStatus` | `ACTIVE`; `PAIDOFF`; `CLOSED`; `DEFERRED` (repayment on hold: a deferment, or not yet in repayment). Show something sensible for each; don't assume only `ACTIVE`. |

### 3.3 If you don't have the account number

You can always find a loan from **your own ID for it**, which you have for every grant you sent:
`GET /api/v1/loans?sourceLoanId=SCH-000123` returns the same loan reply as above. Its `people` list holds the borrower (`role` `B`) and their `accountNumber`;
store it, and from then on use section 3.1.

There is **no search by name, SSN, email or date of birth**, on purpose.

## 4. What Pegasus does not give you

So you don't build a screen that can't be filled:

- **No list of "all loans of this agency"** and no search for a person. You ask about a loan or person whose number you hold.
- **No bills, statements or letters** (PDFs). Pegasus sends bills and letters itself.
- **No payments older than the last 10**, and no full payment history.
- **No payoff quote for a chosen future day**, and no repayment schedule. You get today's payoff and `dailyInterest`.
- **No SSN, date of birth, driver license or full bank account number**, ever.
- **No sign-in or password for borrowers.** That is yours.

If your screen needs one of these, ask Nelnet: it can be added to the API, but it is not there today.

## 5. Errors and how a borrower page should react

| You get | It means | A borrower should see |
|---|---|---|
| `200` | The data | The data |
| `401` | Your key is missing, unknown or switched off | "We can't show your loans right now. Please try again later." Alert your own team: this is yours to fix. |
| `403` | Your key lacks the **View accounts** switch | The same message. Alert your own team and ask Nelnet. |
| `404` | That loan or person doesn't exist **or isn't one of yours** (they look the same on purpose) | If you stored the number yourself, treat it as a data problem and alert your team. Don't tell the borrower the loan doesn't exist. |
| `5xx`, timeout | A fault, or Pegasus is busy | "Try again in a few minutes." Reading is safe to repeat. Don't retry in a tight loop. |

`401`, `403` and `404` have no body. Show the page your **own** grants even when Pegasus can't answer, with a note that the other loans can't be shown right now.

**Pace.** Pegasus enforces no request-rate limit today and has no agreed response-time commitment, so please keep to a polite pace: a borrower's page view should make
one `people` call and one `loans` call per loan shown (a few in all), and **don't poll**. If you cache anything, keep it for the borrower's session at most: the money
figures change nightly, and the payoff changes daily.

## 6. Security and privacy: what you must do on your side

- **Authenticate the borrower yourself**, every time. Then use **only** the account number (or loan numbers) **you stored for that signed-in borrower**.
  **Never take an account number or loan number from the browser** (a URL, a form field) and pass it on: your key can read **every** loan your agency sent, so a
  borrower who could change a number in the request would be reading someone else's loan.
- **Keep the API key on your server.** Never put it in a web page, a mobile app, or a log. The borrower's browser must call **your** server, never Pegasus.
- **Don't show other people's details.** A loan reply's `people` list names everyone on the loan, with their account numbers, and includes any **co-signer** (`C`) and
  **references** (`R`). Show the signed-in borrower only their own details; don't show anyone else's name or account number.
- **Show a person only the loans where their `role` is `B`** (they are the borrower). `R` means they are only a reference on someone else's loan: it isn't their loan and they must never see it.
  `C` means they co-signed: **whether a co-signer may see the loan's figures is a Nelnet business decision** (section 8), so until it is answered, leave `C` loans out.
- **Don't store or log what you read.** A loan reply holds names, addresses, phone numbers and balances. Keep it out of logs, analytics and error reports. Use **HTTPS** only.
- **Test with made-up people only** in the test system, never real borrowers.

## 7. A test plan for this feature

1. **Load three test grants** for one made-up student across two batches (use the codes Nelnet gives you). Check that the second and third results carry the **same**
   `borrowerAccountNumber` and different `loanNumber`s, and that you stored them.
2. **`GET` the person** with your stored account number. Check the three loans, and their `role` and `loanStatus`. Add a loan where the student is only a co-signer or a
   reference and check your page leaves it out.
3. **`GET` each loan.** Check the figures against what you sent: `principalBalance`, `interestRate` (set by the loan program), and the payment term
   (which may have been raised, see the load reply's `warnings`).
4. **Find a loan from your own ID** with `?sourceLoanId=`, and a `404` for an ID that was never sent.
5. **Merge** with a current grant that is only in GrantPro and check nothing shows twice.
6. **Break it on purpose:** a wrong key (`401`), a number that isn't yours (`404`), Pegasus unreachable. Check the borrower page still shows your own grants.
7. **Try to cheat:** sign in as one test student and change the number in the request to another student's. Your server must refuse it before it ever calls Pegasus.

## 8. Still to be confirmed with Nelnet

- **Base URLs** for test and production, and how the production key is issued (as in the integration guide).
- **Your key's switches:** this feature needs **View accounts**. Ask for only that unless you also want contact or ACH changes.
- **Co-signers:** whether a co-signer may see the loan, and what of it (section 6).
- **A single "all my loans" call.** Today the borrower view takes one `people` call plus one call per loan. If that is too slow or too many calls for your screens,
  tell Nelnet: a call that returns the person's loans with their figures together could be added.
- **Payoff detail:** the reply doesn't itemize the returned-payment and skip-tracing fees included in `payoffAmount`.
- **Limits and service levels:** none is enforced or agreed yet (section 5).

## 9. Support

Questions, a new key, or a new switch: contact the Pegasus team at Nelnet. When you report a problem, give the **loan number or account number** (never an SSN, a bank number or
an API key), the time with its time zone, and the HTTP status.

*Document version: 2026-11-24, matching the Pegasus API as built on that date (routes under `/api/v1`).*
