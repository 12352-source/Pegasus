# 01 — Business Requirements

## 1. Purpose

Service scholarship-to-loan accounts that originate on an external system. Loans arrive through an API
load. Once a loan is loaded, this system is the system of record for servicing it: balances, interest,
payment terms, payments, fees, delinquency, credit reporting and the people tied to the loan.

## 2. In scope (version 1)

### Data and loading
| ID | Requirement |
|----|-------------|
| R-01 | Accept loans, with their people, from the originating system through a secure API. |
| R-02 | Store people (borrowers, cosigners, references) with full demographics, multiple US and non-US addresses (each with a returned-mail code), multiple phones, email, driver license and SSN. |
| R-03 | This system assigns each person a unique **account number** and each loan a unique **loan number**. Each counts up from 1, with separate counters (see the data model, "Number assignment"). |
| R-04 | Store lenders, including US or foreign address, staff and call-center phone numbers, ACH details, the ACH interest-rate discount and Metro 2 header information. |
| R-05 | Store loan programs (loan type), each owned by one lender, with minimum payment, maximum term, fixed/variable rate, whether 0% is allowed, days from interest start to first payment, late fee rule, late schedule and whether the program reports to the credit bureaus. |
| R-06 | Store loans, each linked to its lender and program, with a status (`ACTIVE`, `PAIDOFF`, `CLOSED`), balances, interest, fees, payment method (ACH or paper bill), ACH details, one borrower, an optional cosigner and up to three references. |
| R-07 | Store one or more payment-term records per loan, with one marked as current. ✅ (Q-88) The terms are steps in one monthly schedule; the current one is the step the next due date falls in, kept up to date by the system. |
| R-08 | Store variable interest-rate schedules (identified by a GUID) with dated rate entries. Variable-rate loans point to one schedule. |

### Interest and payments
| ID | Requirement |
|----|-------------|
| R-09 | **Simple daily interest, actual/actual.** Each day's interest = principal balance × annual rate ÷ number of days in that calendar year: **365**, or **366** in a leap year. A period that crosses a year end uses each year's own day count for its days. |
| R-10 | ✅ (Q-09, changed 2026-11-10) Payments are applied in this order: **1. late fees owed, 2. interest owed (past-due interest, then current interest; the system keeps one interest balance, so both are paid in that one step), 3. principal.** This is the HELMS order and the usual one for educational loans. |
| R-11 | Record payments with the interest, late fee and principal split, and effective and processed dates. Payments are reversed, never deleted. |
| R-38 | ✅ (Q-91) **Payment application codes.** A control table of codes staff can pick when posting a payment: standard order, principal only, interest only or late fees only, and whether the payment moves the due date. The choice stays with the payment when it's reapplied. A single-balance payment can't be more than that balance. |
| R-35 | ✅ (Q-88) **Terms must pay off the loan.** When terms are saved, the system plays every remaining payment forward (paid on its due date, interest → late fees → principal, no new late fees, at the loan's current rate including any ACH discount). Terms that leave money owing aren't saved; the user is shown the payment, or the number of payments, that would pay it off. Terms that pay off early are saved with a warning. A loan can have several term steps (for example a lower payment first, or a change of due day), with no more than 2 months between payments. |
| R-36 | ✅ (Q-88) Payment terms are **optional** in a loan load. Missing terms are made up (the program's maximum term, level payment, at least the minimum). Terms sent that don't pay off are accepted with the payment raised until they do; the response says so. |
| R-37 | ✅ (Q-88) Every change of terms creates a **Loan Repayment Disclosure**, sent in the nightly letter run. Its APR, amount financed, finance charge and total of payments are worked out and saved when the terms are saved. ✅ (Q-89) New loans get one too, and staff can ask for one; see R-46 – R-48. |
| R-39 | ✅ (Q-96) **Billing groups.** ✅ (Q-106: **every active loan is in a group**, numbered 50–74 per borrower, set automatically when the loan is loaded.) A borrower with several loans can have them billed together: a billing group holds one payment method, one bank account and one due day for its loans. A loan can be in at most one group, and a group holds at most 16 loans (Q-98). Every loan in a group has the same borrower and the same lender, and the same due day. |
| R-40 | ✅ (Q-96) **Group payments.** Staff can post one payment to a billing group. The system splits it across the group's loans in proportion to each loan's share of the group's latest bill (its scheduled payment when there is no bill yet; Q-106), shows the split before it's posted, and posts each piece as an ordinary payment on its loan. Leftover cents go to the loan with the largest scheduled payment. A share bigger than its loan's payoff pays that loan off and the rest is split over the other loans. A group payment is reversed as a whole. |

### Delinquency
| ID | Requirement |
|----|-------------|
| R-12 | Each loan program has a **late fee rule**: a fixed dollar amount, or a percentage of the **scheduled payment**, with a minimum and a maximum fee. |
| R-12a | Each loan has a **next payment due date**. A payment of at least the program's **on-time percentage** of the scheduled payment moves the date forward one month. A payment of 2× the scheduled payment moves it two months, 3× moves it three, and so on. Money left over that doesn't meet the percentage is kept as a **partial payment amount**. It counts toward the next month, but is used only for moving the due date; the money itself is always applied to the loan right away. |
| R-12b | Payment due days are always the 1st–28th. A first due date that falls on the 29th, 30th or 31st moves to the 1st of the next month. |
| R-13 | Each loan program has a **late schedule**: a list of *days late → action*. Actions are email, staff phone call, letter, or charging the late fee. Example: 10 days → email, 15 → call, 20 → letter, 30 → late fee. ✅ (Q-85) Each bucket has an **Assess late fee** checkbox, so each program decides at which days late a fee is charged. ✅ (Q-87) A failed action is tried again once. ✅ (Q-86) Rolling delinquency carries on: steps are measured by days late and **re-armed** when payments bring the loan below a step's days, so a borrower who is still behind isn't sent the first step again. |
| R-14 | A nightly job works out how many days each loan is past its **next payment due date**, and creates any late-schedule actions that are due. Each step fires **once per missed due date**. |
| R-14a | The system sends emails itself through one mail server, shared by all lenders. It stores the server address, port and login ID. The password is kept in a password vault (encrypted in the database only in development). |
| R-14b | Letters are produced from **hot-fielded PDF templates** that staff create: each named field in the PDF is filled with the matching loan or person value, then the PDF is flattened and saved. |
| R-15 | Every delinquency action is recorded on the loan (what, when, outcome, who). Staff calls appear in a work queue until a staff member records the outcome. |
| R-16 | Every letter shows both the person's **account number** and the **loan number**, with the person's role code (**B** for borrower). |

### Credit reporting
| ID | Requirement |
|----|-------------|
| R-17 | Only loans whose program has *report to credit bureaus* turned on are reported. |
| R-18 | Each lender stores the information needed for the Metro 2 Header Record (bureau program IDs, reporter name, address and phone, furnisher ID). |
| R-19 | Every monthly reporting cycle saves a snapshot of what was reported for each loan. At least the latest **24 months** are kept and form the Metro 2 Payment History Profile. |

### Monthly bills ✅ (Q-97, in scope since 2026-11-05)
| ID | Requirement |
|----|-------------|
| R-42 | A nightly **billing run** makes a monthly bill for every active loan. A billing group gets **one bill** listing its loans; a loan alone in its group gets its own (every active loan is in a group, Q-106). Borrowers on ACH get one too, marked as an automatic debit, so they know what will be taken and when. |
| R-43 | Each loan program sets how many days before the due date its bills are made (**default 21**). A paid-ahead borrower still gets a bill, showing $0.00 due and their next due date. |
| R-44 | Bills are filled from a staff-made **hot-fielded PDF template** (the `Bill.*` field names in [docs/samples/InstallmentBillTemplate.pdf](samples/InstallmentBillTemplate.pdf)), flattened, kept, and put in the network print folder (Q-48) to be mailed. **Total due = amount past due + this month's installment + unpaid late fees.** The payment summary covers activity **since the previous bill**. |
| R-45 | Each lender stores what the bill prints about it: a payment mailing address, website, bill reference code and bill template. Staff keep **bill messages** per lender (optionally per program) with start and end dates. |

### Repayment disclosures ✅ (Q-89, built 2026-11-05)
| ID | Requirement |
|----|-------------|
| R-46 | A nightly **letter run** makes the **Loan Repayment Disclosure** (the *Loan Conversion to Repay* letter, a staff-made hot-fielded PDF using the `TILA.*` field names in [docs/samples/LoanConversionToRepayTemplate.pdf](samples/LoanConversionToRepayTemplate.pdf)) when loans are added and when payment terms are saved. |
| R-47 | **One per loan group:** a billing group's loans share one disclosure; new loans for the same borrower and lender loaded the same day share one (up to 16 loans); other loans get their own. Page 1 shows the loans combined (amounts added up, one APR for all their payments, a month-by-month schedule); page 2 lists each loan. |
| R-48 | Staff can **ask for a disclosure** on a loan (or its group); the next nightly run makes it. It's mailed to the borrower through the print folder; returned mail holds it, as for bills. |

### ACH (NACHA) files ✅ (Q-72, in scope since 2026-11-03)
| ID | Requirement |
|----|-------------|
| R-24 | Build NACHA debit files that pull scheduled payments from borrowers on ACH. One file per lender per run, using the lender's NACHA settings (bank IDs and names, company name and ID, entry description, service class, entry class). |
| R-25 | The pull date is a loan program setting: on the due date, or a set number of days before it. |
| R-26 | Optional per lender: a **balanced file** (an offsetting credit to the lender's own ACH account) and **prenotes** ($0 test entries before a borrower's first real debit, with a wait of at least 3 banking days). |
| R-27 | The system writes the file; sending it to the bank is done outside this system. |
| R-41 | ✅ (Q-96) A billing group on ACH is debited as **one entry**: the total of its loans' scheduled payments. The debit is posted as a group payment (R-40), and a return reverses every loan's piece. |
| R-28 | An ACH payment that the bank returns (R01 insufficient funds, R02 account closed, …) is reversed with its NACHA return code. Staff enter returns on the Payments page; importing the bank's return file may come later. |
| R-29 | Each loan records which **agency** sent it (its source), taken from the Loan Load API key. A source loan ID only has to be unique within its agency. |
| R-30 | ✅ (Q-80) Staff can key in new loans on a **Loan Entry** page, in test and in production, as if the agency had sent them through the Loan Load API: same checks, duplicate protection, person matching and batch log. They pick the agency (one of the API keys), and either fill in a form for one loan or paste a batch in the API's JSON format. The loans, people and batch log record the staff member who keyed them. Needs its own permission. |
| R-31 | ✅ (Q-81) A loan can carry an optional **source account number**: the account number the agency's system uses for it. Unique within the agency, shown on the loan, available to letters and emails, not searchable for now. |

### Account access for other systems ✅ (Q-101, built 2026-11-06)
| ID | Requirement |
|----|-------------|
| R-49 | A borrower web portal, or the agency's own system, can use the API to **see** a loan: status, interest rate, principal, interest and late fees owed, **payoff as of today plus the daily interest**, next payment due date and amount, and the **last 10 payments** (reversed ones marked). |
| R-50 | They can **change a person's contact details**: email, primary mailing address and phones. Changes are **saved at once**. Name, SSN, date of birth and driver license can't be changed this way. A changed email **queues a notice to the old address**, sent once the email sender is built (Phase 7). |
| R-51 | They can **sign a loan up for ACH, change its bank account, or stop ACH**, sending the borrower's online consent (when, from which IP address, which agreement text). Pegasus keeps the consent as a NACHA `WEB` authorization and applies or puts back the ACH rate discount as it does for staff (Q-13). Loans in a billing group, and loans that aren't active, are refused. |
| R-52 | Each API key has **switches** for what it may do: load loans, view accounts, update contact details, change ACH. A key only ever reaches **loans its own agency sent** and the people on them. Anything else is "not found". |
| R-53 | Changes made through the API are **audited under the API key** (each key has its own user), not as SYSTEM. |
| R-54 | ✅ (Q-102) While a person has an identity theft claim that's **claimed or confirmed**, the API refuses every change to them: contact details, and ACH on any loan they're on. The refusal doesn't say why. Administrators manage the keys on an **API Clients** page. |
| R-55 | ✅ (2026-11-09) The cash / non-cash report shows **loan-level detail**: each loan's opening balances, the day's transactions and its closing balances. See [09-reports.md](09-reports.md). |
| R-56 | ✅ (2026-11-09) A daily **Bills made** report lists the bills made on a day, by lender and bill type, with each bill's loans. See [09-reports.md](09-reports.md). |
| R-58 | ✅ (Q-105) Pegasus makes the **SCRA request file** for the Department of Defense (DMDC): every borrower with an active loan or one paid off recently, asking for their active duty status today. Staff upload it on the DMDC website. See [02](02-data-model.md#scra-check-with-the-department-of-defense--q-105-r-58--r-60). |
| R-59 | ✅ (Q-105) Staff load DMDC's **return file**. Each borrower's result (active duty, dates, certificate ID) is **saved on the person** and shown on the People page. A match doesn't start the SCRA benefit (Q-92). |
| R-60 | ✅ (Q-105) The **SCRA Checks** page lists each check with its matches, problems and errors, with PDF and CSV downloads. SSNs are never saved in a file or shown in full. |
| R-61 | ✅ (2026-11-09) A daily **Disclosures made** report lists the Loan Repayment Disclosures made on a day, by lender and reason, with each disclosure's loans and Truth in Lending figures. See [09-reports.md](09-reports.md). |
| R-57 | (2026-11-09, planned) A daily **ACH debits extracted** report for each ACH file, built together with the ACH file (Q-72, Q-75). See [09-reports.md](09-reports.md). |

### Settings and reports
| ID | Requirement |
|----|-------------|
| R-32 | ✅ (Q-82) System-wide business decisions that may change, starting with when the business day ends, are kept in a **settings table** that administrators change on a Settings page, not in code or configuration files. |
| R-33 | ✅ (Q-83) A daily **cash / non-cash** report per lender checks that every change to every loan's principal, interest and late fees is explained by a transaction, and lists each exception (an **advice**) for staff to review. See [09-reports.md](09-reports.md). |
| R-34 | ✅ (Q-83) The website has a **Reports** section in the left-hand menu. Each report has its own permission, and can be viewed on screen and downloaded as PDF and CSV. |

### Security and audit
| ID | Requirement |
|----|-------------|
| R-20 | Users sign in with their Active Directory account. |
| R-21 | Each user has a permission for **each field**: **N** (cannot see it), **I** (inquiry: view only), **U** (update). These are stored as one row per user and field. |
| R-22 | The website has one page per table. `N` fields are hidden and `I` fields are read-only. The server enforces these permissions too, so a user can't get around them by calling the server directly. |
| R-23 | Every change records who made it and when (last-updated user and date on each row, plus a full change history). |

## 3. Assumed (confirm in 07-open-questions)

| ID | Assumption |
|----|------------|
| A-01 | The ACH discount is subtracted from the rate while a loan is on ACH, and added back if it leaves ACH (Q-13). |
| A-02 | A loan's variable rate on a given date is the schedule entry whose start and end dates cover that date (Q-11). |
| A-04 | Printing and mailing the generated letter PDFs is done outside this system (Q-48). |
| A-05 | Building the monthly Metro 2 file is in scope. Sending it to the bureaus is done manually or by a separate file-transfer process (Q-30). |

## 4. Out of scope (version 1, unless decided otherwise)

- Originating loans, or converting a scholarship to a loan. The originating system does this before
  sending the loan here.
- Sending ACH (NACHA) files to the bank (building them is in scope: R-24 – R-28).
- Emailing monthly bills (they're mailed; R-44). Year-end tax statements.
- Collections beyond the late schedule, deferment, forbearance and handling credit-report disputes.
- Building a borrower-facing self-service portal. (A portal built elsewhere can use the account access API: R-49 – R-53, Q-101.)

## 5. Non-functional requirements

| Area | Requirement |
|------|-------------|
| Data protection | SSN, driver license, bank account numbers and the mail server password are encrypted at rest, shown masked by default (for example `***-**-1234`) and never written to logs. |
| Audit | Every insert, update and delete is written to an audit table: who, when, table, field, old value, new value. |
| Retention | Credit-report snapshots: at least 24 months on every loan. Overall retention period to be decided (Q-19). |
| Accuracy | Money is stored as `decimal(19,2)` and rates as `decimal(9,6)`. Interest is kept in dollars and cents too: each day's interest is rounded to the cent, half up (Q-29). Never floating point. |
| Dates | Business dates use `date`. System timestamps use UTC `datetime2`. |
