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
| R-12 | Each loan program has a **late fee rule**: a fixed dollar amount, or a percentage of the **scheduled payment**, with a minimum and a maximum fee. ✅ (Q-113, 2026-11-13) A loan is charged **one late fee per missed installment**: if April's payment is deemed late, no more fees until May's is deemed late. A percentage fee is based on the installment **less any positive partial payment amount** for the oldest missed installment; later missed installments use the full scheduled payment (a $100 payment with a $10 partial: April on $90, May on $100). |
| R-12a | Each loan has a **next payment due date**. A payment of at least the program's **on-time percentage** of the scheduled payment moves the date forward one month. A payment of 2× the scheduled payment moves it two months, 3× moves it three, and so on. Money left over that doesn't meet the percentage is kept as a **partial payment amount**. It counts toward the next month, but is used only for moving the due date; the money itself is always applied to the loan right away. |
| R-12b | Payment due days are always the 1st–28th. A first due date that falls on the 29th, 30th or 31st moves to the 1st of the next month. |
| R-13 | Each loan program has a **late schedule**: a list of *days late → action*. Actions are email, staff phone call, letter, or charging the late fee. Example: 10 days → email, 15 → call, 20 → letter, 30 → late fee. ✅ (Q-85, changed by Q-113) One step carries an **Assess late fee** checkbox: it sets the days late at which each missed installment is charged its fee (see R-12). ✅ (Q-87) A failed action is tried again once. ✅ (Q-86) Rolling delinquency carries on: steps are measured by days late and **re-armed** when payments bring the loan below a step's days, so a borrower who is still behind isn't sent the first step again. |
| R-14 | A nightly job works out how many days each loan is past its **next payment due date**, and creates any late-schedule actions that are due. Each step fires **once per missed due date**. |
| R-14a | The system sends emails itself through one mail server, shared by all lenders. It stores the server address, port and login ID. The password is kept in a password vault (encrypted in the database only in development). |
| R-14b | Letters are produced from **hot-fielded PDF templates** that staff create: each named field in the PDF is filled with the matching loan or person value, then the PDF is flattened and saved. |
| R-15 | Every delinquency action is recorded on the loan (what, when, outcome, who). Staff calls appear in a work queue until a staff member records the outcome. |
| R-16 | Every letter shows both the person's **account number** and the **loan number**, with the person's role code (**B** for borrower). |

### Deferred loans ✅ (decided 2026-11-16; the trigger is Q-131 – Q-133)
| ID | Requirement |
|----|-------------|
| R-76 | A **loan program can load its loans in a deferred status** (a choice on the Loan Program table: `LoadsDeferred`). A deferred loan has **no payment terms and no repayment disclosure is sent**. **No payment is required.** The only thing that happens to it is that **interest accrues**. It has no due date, so it is never late and no late fee, bill or late-schedule step applies. |
| R-77 | A deferred loan has a **repayment trigger date**: the date its **repayment terms are to be generated**. On that date it stops being deferred, gets its payment terms and its repayment disclosure, and becomes an ordinary active loan. How the date is set and what generates the terms is Q-131. ✅ (users, 2026-11-17) A **number of days before** the date (or before a deferment ends) the **pending terms are created and the repayment disclosure is sent**: Q-131 (g). |
| R-78 | The loan load (API and Loan Entry page) knows the program's deferred choice: a loan to a deferred program loads without a payment term. Any term sent for it is ignored with a warning. |
| R-79 | Staff can see on the loan that it is deferred and when it will go into repayment. Nothing here changes payments already posted or a loan that is not deferred. |
| R-80 | ✅ (2026-11-17) A loan **already in repayment can be deferred** too, not only loaded deferred, and later return to repayment. While deferred, interest keeps accruing. |
| R-81 | ✅ (2026-11-17; 2026-11-18: each loan program lists which types it allows and the one type its loans load into, or none for straight into repayment; interest is never capitalized) There are **several types of deferment** (in-school, forbearance, and probably others, Q-134), kept in a table administrators maintain. Each deferment records its type, start, expected end and actual end. |
| R-82 | ✅ (Q-135, answered 2026-11-19) When a loan in repayment is deferred, its payment terms are **kept as history** (cut back to the payments that came due, which count toward the program's maximum), not archived elsewhere or deleted; new terms are generated when repayment resumes, with a new repayment disclosure. A loan that is **behind** can be deferred (its own permission) and comes out **not delinquent**; the person is asked whether to **waive late fees**; the start can be **back-dated** (its own permission); queued bills are cancelled and ACH is paused; the partial-payment counter restarts at $0.00. |

### Loan timeline ✅ (decided 2026-11-17; the event list is partly proposed, Q-136)
| ID | Requirement |
|----|-------------|
| R-83 | ✅ A loan keeps a **timeline of milestone events** over its life: what happened to the loan, as opposed to the change history of who changed which field. Staff see it on a **Timeline** tab on the loan. |
| R-84 | ✅ The timeline includes: **loan loaded; repayment terms generated, with the terms shown; deferment begins and ends; ACH begins and ends; variable-rate changes**, and (Q-136, answered 2026-11-19) terms changed, status changes, fees charged and waived, disclosures sent, forgiveness and delinquency milestones. Built 2026-11-19 except variable-rate changes and forgiveness, which wait for those features. |
| R-85 | ✅ Events are written by the service that does the thing, in the same transaction, and are **never edited or deleted**; a mistake is corrected with a new event. They never contain an SSN, driver license or bank account number. |

### Fees other than late fees 🟡 (raised 2026-11-17; Q-137 – Q-139)
| ID | Requirement |
|----|-------------|
| R-86 | ✅ (users, 2026-11-17; answered 2026-11-19, Q-137) A **returned payment fee** (an **NSF assessment**) can be charged when a payment is returned for **insufficient funds**: a bounced check, or an ACH debit the bank returned. The amount is **fixed per program, with a maximum**. Reversing a payment with the new reason **Returned** offers the fee and staff confirm it; an ACH return file (Phase 7b) charges it automatically. **Once per returned payment**, no yearly limit. It can be **waived** (Q-34 permission) and **switched off per program** until Compliance answers (Q-137e). |
| R-87 | ✅ (users, 2026-11-17; answered 2026-11-19, Q-139) A **skip tracing fee** can be charged for **the work of finding the borrower** after the lender gets returned mail. The amount is **fixed per program, with a maximum**. **Staff choose** to charge it and must write a **note** of what they found. It can be charged **again** for a later effort, each time with its own note. The system **refuses** it for a borrower under **SCRA protection** (Q-93) or with an **identity theft claim** (Q-78), and it can be **switched off per program**. Whether it is limited to a real vendor cost: Q-139c (Compliance). |
| R-88 | ✅ (2026-11-19, Q-138) Each fee is a recorded transaction, appears on the loan's timeline, can be waived with a reason (Q-34), and shows on the cash / non-cash report like the late fee. The late fee (R-12) is unchanged. **Each fee type has its own balance** (assessed, paid, waived), apart from the late fee balance. A payment applies **late fees → returned-payment fees → skip-tracing fees → interest → principal**. The new fees are **outside the program's lifetime late fee maximum**. The Loan page shows each balance separately. |

### Grace, Metro 2 level, lender access, SCRA status and required letters 🟡 (raised 2026-11-17; Q-140 – Q-144)
| ID | Requirement |
|----|-------------|
| R-89 | ✅ (2026-11-18) The users reviewing the system asked for **grace periods** as well as deferments (R-76 – R-82). **Resolved: grace is the same as a deferment.** A loan that loads "in grace" is set up in a deferred status (R-76): no payment is due until its repayment date (R-77). No separate feature. The open points are Q-131. (Earlier text:) The users believed grace periods were needed, as well as deferments (R-76 – R-82). What a grace period is, how it differs from a deferred loan and where it is set: Q-140. Nothing is built until it is answered. ✅ (business, 2026-11-18) **A loan may load in a grace status, and a date of repayment then begins.** GrantPro (Nelnet's grant software) will send the loans. Proposed: grace is a loan status plus a repayment date, handled like R-76 / R-77; details Q-140 (g – k). What GrantPro's no-interest loans look like and what Pegasus would take over from ECSI: Q-148. |
| R-90 | ⚠ **Metro 2 reporting data** (the header and furnisher fields) is kept on each **Lender** today. The business asks whether it should instead sit at an **overall (whole-system) level**, with a lender's own data only when it differs: Q-141. |
| R-91 | ⚠ A **user can be limited to certain lenders**: each user has a list of lender codes they may work with (no list = all lenders, Q-142). The limit covers every page, report, search and the account API, not just the lender's own page. Proposed; it is added on top of the field permissions (docs/03), not instead of them. |
| R-92 | ✅ (2026-11-17) The **person record stores the person's SCRA status, with a start date and an end date.** How it is set (the DMDC return of R-59, staff, or both) and the allowed values: Q-143. It is information about the person; it **doesn't by itself start the SCRA benefit on a loan** (Q-92, Q-105). |
| R-93 | 🔴 Private lenders must send certain **letters** (the **BCF, LAD and LCD** letters). The business is **researching whether they are required when a grant or scholarship becomes a loan**. **Open issue: don't build them** until it is answered (Q-144). |

### Forgiveness 🟡 (raised 2026-11-16; rules not yet specified, Q-127 – Q-130)
| ID | Requirement |
|----|-------------|
| R-72 | A loan arrives with a balance and **can later be forgiven**: the borrower's obligation to repay is lessened. Forgiveness can reduce **principal** and **interest** (whether late fees too is Q-130). Forgiven money is not paid by the borrower: it is recorded as a **non-cash** transaction, never as cash. |
| R-73 | A forgiveness is **posted as a payment transaction of its own kind** (a "Forgiveness" payment), so it appears in the loan's payment history, the transaction journal and the cash / non-cash report like any other change to a balance. It can be posted **manually** by staff, from an **input file**, and possibly through the **API** (Q-129). Like a payment, it can be reversed, never deleted. |
| R-74 | **Who and what may be forgiven comes from a rules engine** (eligibility, how much, and of which balance). The business is writing that specification; **nothing is designed or built until it arrives** (Q-127). The engine decides; the posting of the result is R-73. |
| R-75 | Forgiven amounts are reported to the IRS at **year end** (a 1099, most likely 1099-C, Cancellation of Debt; the form, thresholds and what counts are Q-128). Pegasus produces the year-end report or file and a copy for the borrower. This **replaces** the earlier "year-end tax statements are out of scope". |
| R-94 | ✅ (2026-11-17) A borrower can be sent a **forgiveness application form** (the sample is the federal *Public Service Loan Forgiveness (PSLF) & TEPSLF Certification & Application*, [Reference_Source_code/public-service-application-for-forgiveness.pdf](../Reference_Source_code/public-service-application-for-forgiveness.pdf)). Staff can **ask for one to be sent** to a borrower, as for a repayment disclosure (R-48). |
| R-95 | ✅ (2026-11-17) The form can also be **sent to borrowers every year**. This is **optional**: a program chooses whether to send it yearly (when, and to whom: Q-146). |
| R-96 | ✅ (2026-11-17) The form belongs to the **loan program**: **each program can have its own form, and a program can have none** (no form: nothing is sent, and a request for one is refused with a message). Like the disclosure template (R-37), it is a staff-made **PDF form template** uploaded on the Bill and Letter Templates page and chosen on the Loan Programs page. The form is **fillable**: Pegasus fills only the **borrower's own boxes**, prints the **account number and loan number at the top right of every page** (the `-pegasus-names.pdf` sample has them, Q-146b), and **never prints the full SSN** (at most the last 4, or the box is left empty; Q-146a). Everything else on it is for the borrower and employer. What is recorded about each form sent: Q-146. It goes with the forgiveness rules (R-72 – R-75) but **doesn't decide who is forgiven** (R-74). |
| R-98 | ✅ (business, 2026-11-18) **Pegasus sends GrantPro a monthly default file**: the borrowers whose loans are in default, as ECSI sends one to MASSAid today (Q-148). It is the one thing Pegasus sends back; GrantPro otherwise only sends loans in. ⚠ How default is decided, the file layout, full or changes only, the transfer method and **whether a full SSN may be in it** (Pegasus never prints or logs one) are open: Q-148 (d1 – d6). Nothing is built until Q-148 (d6) is answered. ✅ (business, 2026-11-18) **A loan program sets the number of days past due before default**, and **a special default letter is sent when a loan goes into default** (proposed: `DaysToDefault` and `DefaultLetterTemplateCode` on the loan program, a `DEFAULT` loan status, Q-148 d1). |
| R-97 | ✅ (users, 2026-11-17) **Reduced-payment plans.** A borrower can ask for **lower payments for a while**: for example a loan set up as $100 for 120 payments from 2026-01-01, paid on time, is changed in November to **$75 for 12 payments from 2027-01-01, then $90 for 12 payments from 2028-01-01** (any number of payments in each step), and **the rest of the payments are worked out by Pegasus** the way the original terms were. Staff enter the steps **together on the Payment Terms page**, the page shows the worked-out rest and the payoff check, and **one save** adds every step with **one** repayment disclosure. A reduced step **may be below the program's minimum payment, only for staff granted that permission** (Payment Term › Is Reduced Payment), and must pay **at least one month of interest**. **How many payments are left is counted over the whole life of the loan**: the program's maximum number of payments **minus every payment already counted in the earlier steps** (made or scheduled), so a loan that made 18 payments and then went into deferment returns to repayment with the maximum minus 18. Details in 02, "Reduced-payment plans"; open points Q-147. |

### Service-obligation forgiveness ⚠ (raised 2026-11-20; one client's program, proposed, not built; Q-153 – Q-160)
A client runs a **teaching fellowship** (the sample is the *MI Future Educator Fellowship*, Michigan). It is the first real set of forgiveness rules, so it is the **first answer to Q-127** (the rules engine) for **that program only**. Everything here is a proposal for the business to confirm; **nothing is built until the 🔴 questions in Q-153 – Q-160 are answered**.

| ID | Requirement |
|----|-------------|
| R-100 | ⚠ A student who receives the award **agrees to work as a certified teacher in the state** (a public school, non-public school, or a qualifying public or non-public preschool program). The **years of service owed depend on the years of funding**: **1 year of funding = 3 years of service, 2 = 4, 3 = 5**. **Teaching in a critical-needs district makes it 3 years whatever the funding.** The table is **kept per loan program** (not in code) so another client can have other numbers. |
| R-101 | ⚠ If the student **does not complete the service** and/or **does not finish the teacher certification program (the EPP)**, the award **converts to a loan**: **0% interest**, **10-year repayment term, plus any approved deferment**. The loan is the **sum of every award that converted, minus a proportionate amount for the qualifying service already done** (R-102). The borrower also owes **collection costs and fees** the lender's agency (the State Treasury here) adds (Q-157). |
| R-102 | ⚠ **Service done is credited as forgiveness**: each period of qualifying teaching, **verified by an Employment Verification form**, forgives its share of what would otherwise be owed (proposed: the loan times *service credited ÷ service required*, Q-155). It is posted as a **Forgiveness payment** (R-73): **non-cash, principal**, in the payment history, the journal and the cash / non-cash report. Full service forgives the whole balance and the loan ends as **FORGIVEN** (Q-26). |
| R-103 | ⚠ **Stop and refund.** A borrower **already repaying** who then **gets a teaching job** can have the loan **stopped** while they finish the rest of the service. **When the service is completed, every payment they made is refunded** (Q-156). A stopped loan **bills nothing, charges no late fees, is not delinquent and is not sent letters about payments**, as with a deferment (R-80), but it is **its own reason**, not a deferment type, because it ends in forgiveness and a refund. |
| R-104 | ⚠ The business **tracks each student's service**: the employer, school or district, whether it is a critical-needs district, the start and end dates, the **percent of the school year taught (0, 25, 50, 75 or 100%)**, any **FMLA leave**, the months credited, and the date the verification form arrived. The sample **Employment Verification Form** (Michigan Department of Treasury, EVF 04/23) asks the borrower for exactly these, is **sent by the lender to the borrower** to keep records accurate, and is to be **returned within 5 business days** by mail, fax or email (Q-161). A **Service** tab on the loan and a **Service Obligations** report (who is owed a verification, who is about to run out of time, who is converted) are proposed. |
| R-105 | ⚠ The **EPP status** of a student (**in progress, completed, not completed**) is **sent by the universities** to the lender's staff, not by the borrower. **A status update sends a letter** (R-106). How the update gets into Pegasus (staff, a file, the API) is Q-158. |
| R-106 | ⚠ **No loan approval or loan confirmation disclosure is sent at the start.** Instead, **when the university reports the EPP outcome**, the student gets one of **two letters** (staff-made PDF templates on the loan program, as the forgiveness form of R-96; Q-159). **Completed:** the **12-month grace period**, when the fellowship becomes a loan, the loan's terms, how to ask for a deferment, a **copy of the Employment Verification form**, how to pay, the **privacy practices** of the lender and the **commonly asked questions**. **Not completed:** the **6-month grace period**, **confirmation that it has converted to a loan**, the terms, how to ask for a deferment, how to pay, the privacy practices and the questions. The letters print the **account number, loan number and role code** (CLAUDE.md) and **never the full SSN**. |
| R-107 | ⚠ The **grace period is a deferment** (R-89): 12 months for a completer, 6 for a non-completer, **set on the program**, then repayment begins on the trigger date (R-77). A deferment period **extends the 10-year term** (R-101, Q-147). |
| R-108 | ⚠ The loan and every change in service (EPP reported, employment verified, service credited, converted, stopped, refund due, forgiven) appear on the **loan timeline** (R-83) and, for money, in the **journal** (R-73). The new fields get **field permissions** (docs/03). Credit reporting, the monthly default file and the 1099 treatment are open (Q-160). |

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
| R-26 | Optional per lender: a **balanced file** (an offsetting credit to the lender's own ACH account) and **prenotes** ($0 test entries before a borrower's first real debit, with a wait of at least 3 banking days). ✅ prenotes built 2026-11-23: sent in the next file after a sign-up or bank change; a bill whose debit date falls before the wait ends is not debited; a returned prenote takes the account off ACH ([02](02-data-model.md#ach-files-origination-returns-and-notifications-of-change--r-109--r-116-proposed-2026-11-20-q-162--q-167), Q-167 a) |
| R-27 | The system writes the file; sending it to the bank is done outside this system. |
| R-41 | ✅ (Q-96) A billing group on ACH is debited as **one entry**: the total of its loans' scheduled payments. The debit is posted as a group payment (R-40), and a return reverses every loan's piece. |
| R-28 | An ACH payment that the bank returns (R01 insufficient funds, R02 account closed, …) is reversed with its NACHA return code. Staff enter returns on the Payments page; ⚠ importing the bank's return file is now specified (2026-11-20): R-112 – R-115. |
| R-29 | Each loan records which **agency** sent it (its source), taken from the Loan Load API key. A source loan ID only has to be unique within its agency. |
| R-30 | ✅ (Q-80) Staff can key in new loans on a **Loan Entry** page, in test and in production, as if the agency had sent them through the Loan Load API: same checks, duplicate protection, person matching and batch log. They pick the agency (one of the API keys), and either fill in a form for one loan or paste a batch in the API's JSON format. The loans, people and batch log record the staff member who keyed them. Needs its own permission. |
| R-31 | ✅ (Q-81) A loan can carry an optional **source account number**: the account number the agency's system uses for it. Unique within the agency, shown on the loan, available to letters and emails, not searchable for now. |
| R-109 | ✅ built 2026-11-20 (step 1; from the ACH file layouts reference, Q-162) The **outbound debit file** follows the Nacha fixed-width layout: every record is exactly **94 characters**, in debit-only batches (service class 225; 200 only for a balanced file, R-26), one **entry per borrower debit** (checking = transaction code **27**, savings = **37**; prenotes use the zero-dollar codes), amounts in cents, padded to a multiple of 10 records. Batches are grouped by **entry class** (PPD and WEB apart, Q-101), company ID, entry description and effective entry date. Extends R-24. |
| R-110 | ✅ built 2026-11-20 (step 1). Every entry gets a **unique 15-digit trace number** (the 8-digit ODFI ID plus a 7-digit sequence), **saved before the file is written** and **never made again** after the file is built. It is the **primary key for reconciling** returns and notifications of change. The entry's identification number is the **loan number**, never an SSN or a bank account number. |
| R-111 | ✅ built 2026-11-20 (step 1). A file is **checked before it is written**, and a file that fails is refused with the reasons: records 94 characters wide; ABA routing number check digit; account type matches the transaction code; amounts in cents; batch header and control agree (service class, company ID, ODFI ID, batch number); entry counts, hashes and debit and credit totals recompute; trace numbers unique; effective date is a **banking day** (Q-74); total records a multiple of 10. Writing the file and sending it to the bank stay separate (R-27). |
| R-112 | ✅ built 2026-11-20 (step 2). The bank's **return file** is loaded into Pegasus (this brings the import R-28 left for later into scope). It **arrives in a folder Pegasus watches** (answered 2026-11-20, Q-162 c): a **job picks it up** every few minutes, once the file has stopped growing, loads it and moves it to a processed or error folder (it is never deleted); staff can also **load a file by hand** on the ACH Files page. Each returned item (an entry plus its **return addenda**, type code **99**) is **matched by its original trace number** to the debit Pegasus sent (amount, company ID and receiver as secondary checks). The payment is **reversed with the reason Returned and the bank's return code** (R01, R02, …), **never deleted**; a billing group's debit reverses **every piece** (R-41); the program's **returned payment fee** is charged **automatically** when it is switched on (R-86, Q-137 b), once per group payment. The same return is **never applied twice** (a duplicate file or item is recognised and skipped), and the **raw records, the file name and the time received** are kept for audit. |
| R-113 | ✅ built 2026-11-20 (step 2; the page to edit the table is next; staff may retry a returned debit whose rule says Retry, built 2026-11-23, see 02, "Retries"). What happens after each return code is set by a **return rules table** that staff maintain, **not by code** (the reference warns against hard-coding it): for each code, whether the debit may be **retried** (and how often), whether the borrower is **taken off ACH** (and the rate discount put back, Q-76), whether it needs **review** by staff or Compliance (an authorization revoked or an entry reported unauthorized stops all debits and starts a review), and whether the returned payment fee applies. Q-163. |
| R-114 | ✅ built 2026-11-20 (step 2; the review page is next). A **Notification of Change** (addenda code **98**) means the payment **went through** but the bank gives corrected account or routing data for **future** debits. It **never reverses the payment**. It goes to a **review list**; staff with the permission **apply** the correction (the old and new values go to the audit history, never shown in full), or reject it. Q-164. |
| R-115 | ✅ built 2026-11-20 (steps 2 and 3: the ACH Exceptions page, with each item's age in days; the daily control totals built 2026-11-23: sent, posted, returned and net expected per lender and day on the ACH Files page, and exceptions older than 2 banking days marked aged; the bank's settled figure is **typed in by staff** on the Daily totals row, with the difference from net expected shown, built 2026-11-24, Q-162; the per-client file names and folders are settings and **site hooks**, docs/12). A return or notice that **can't be matched**, a **rejected** file or batch, and an **unusual** return code (for example one that doesn't belong to PPD or WEB loan debits) are listed as **exceptions** for staff, with an **aged exceptions** list and **control totals** (what was sent against what came back) for **daily reconciliation**. Bank acknowledgments, rejects and settlement reports are **bank-specific**: they are specified once the bank's package is known (Q-162). |
| R-116 | ⚠ Bank account numbers are **never shown in full or logged** (CLAUDE.md): screens show the last 4, the raw return and origination files are kept **encrypted** and open only to staff with a permission, and test files use **made-up accounts**. Changes to the lender's bank setup are **dual-controlled** (Q-166). |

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
| R-59 | ✅ (Q-105) Staff load DMDC's **return file**. Each borrower's result (active duty, dates, certificate ID) is **saved on the person** and shown on the People page. A match doesn't start the SCRA benefit (Q-92). The result is kept on the check (`ScraCheckPerson`); the person's own **SCRA status, start and end date** are R-92. |
| R-60 | ✅ (Q-105) The **SCRA Checks** page lists each check with its matches, problems and errors, with PDF and CSV downloads. SSNs are never saved in a file or shown in full. |
| R-61 | ✅ (2026-11-09) A daily **Disclosures made** report lists the Loan Repayment Disclosures made on a day, by lender and reason, with each disclosure's loans and Truth in Lending figures. See [09-reports.md](09-reports.md). |
| R-62 | ✅ (2026-11-12) Daily **Financial updates** report: every change staff or an API key made to a loan's principal, interest or late fee balance, by day, sorted by borrower or by user. See [09-reports.md](09-reports.md). |
| R-63 | ✅ (2026-11-12) Daily **Demographic updates** report: changes to a person, their email, addresses and phones (not notes), by day, sorted by borrower or by user. |
| R-64 | ✅ (2026-11-12) Daily **Other updates** report: everything else staff changed on loans and their paperwork (for example payment terms), leaving out notes. |
| R-65 | ✅ (2026-11-12) Daily **Control record updates** report: lenders, loan programs and late schedules, variable rates, system settings, email server, templates, bill messages, payment codes and billing groups, added or changed. |
| R-66 | ✅ (2026-11-12) Daily **Security changes** report (administrators): users, field permissions, permission templates and API key changes. |
| R-67 | ✅ (2026-11-12) A **Delinquent loans** report, sorted by days past due, with borrower, loan type, payment info and the date of the last delinquency contact. Works once the delinquency job (Phase 7) sets days past due. |
| R-57 | (2026-11-09, planned) A daily **ACH debits extracted** report for each ACH file, built together with the ACH file (Q-72, Q-75). See [09-reports.md](09-reports.md). |

### Help assistant 🟡 (proposed 2026-11-13, [11](11-help-assistant.md))
| ID | Requirement |
|----|-------------|
| R-68 | A chat panel answers staff questions about **how to do something in Pegasus**, using only the staff guides and field help text, and links to the guide each answer came from (Q-120). Anything else is refused. |
| R-69 | The assistant **never receives, shows or stores borrower data**: it has no access to loans or people, what staff type is scrubbed of SSNs, account and loan numbers, emails, phones, dates of birth and addresses before it leaves the server, and conversations are never saved or logged (only metadata). |
| R-70 | Questions it couldn't answer can be saved, redacted and without the user's identity, for staff to review and delete after a set time (Q-119, Q-123). |
| R-71 | It is a grantable permission, given to every staff role at setup (Q-118), and works with any model provider through one interface (Q-121). |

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
- Emailing monthly bills (they're mailed; R-44). (Year-end tax reporting of **forgiven** loans is now in scope: R-75. Interest statements, such as 1098-E, are not.)
- Collections beyond the late schedule and handling credit-report disputes. (**Deferment** is now in scope, both loans that load deferred and loans put into deferment later: R-76 – R-82. Forbearance is one type of deferment, Q-134.)
- Building a borrower-facing self-service portal. (A portal built elsewhere can use the account access API: R-49 – R-53, Q-101.)

## 5. Non-functional requirements

| Area | Requirement |
|------|-------------|
| Data protection | SSN, driver license, bank account numbers and the mail server password are encrypted at rest, shown masked by default (for example `***-**-1234`) and never written to logs. |
| Audit | Every insert, update and delete is written to an audit table: who, when, table, field, old value, new value. |
| Accessibility | ✅ **Must (users, 2026-11-18; R-99).** Every page, tab and form state meets **WCAG 2.1 level A and AA**: usable with the keyboard alone, with a visible focus, labelled controls, enough colour contrast, tabs and dialogs that work with a screen reader, and captions on video. A page or change isn't done until it passes the accessibility check (`UiCheck a11y`, README), which scans every page and tab with axe-core and must report no violations before a release. What automated tools can't judge (reading order, link wording, screen-reader use at 200% zoom and in high-contrast mode) is checked by hand before go-live. |
| Retention | Credit-report snapshots: at least 24 months on every loan. Overall retention period to be decided (Q-19). |
| Accuracy | Money is stored as `decimal(19,2)` and rates as `decimal(9,6)`. Interest is kept in dollars and cents too: each day's interest is rounded to the cent, half up (Q-29). Never floating point. |
| Dates | Business dates use `date`. System timestamps use UTC `datetime2`. |
