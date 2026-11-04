# 08 — Roadmap

Each phase ends with something you can run and check. Don't start a phase until the 🔴 questions it
depends on are answered.

| Phase | Deliverable | Depends on | You check |
|-------|-------------|------------|-----------|
| **0. Specs** | These documents | — | Review them. Answer [07](07-open-questions.md) |
| **1. Skeleton + database** ✅ *done 2026-10-30* | Solution builds. EF Core creates all tables in a local database. Seed data: 1 lender, 2 programs with late schedules, 1 rate schedule, 1 admin user ✅ all answered | Open the database and check the tables match [02](02-data-model.md) |
| **2. Security** ✅ *done 2026-10-30* | Website project, sign-in (development mode now, Entra ID once Q-52 is answered), Users page, field permissions, permission templates, permission service with tests, field-level audit log writer | Q-20 ✅ | Sign in. Grant yourself I on a field and confirm it's read-only. Set N and confirm it's hidden |
| **3. Reference pages** ✅ *done 2026-11-02* | Lenders (with Metro 2 fields), Loan Programs (with late fee rule and late schedule), Variable Rates pages | Phase 2 | Add and edit records as different test users |
| **4. Loan Load API** ✅ *done 2026-11-02* | `POST /api/v1/loan-loads`, with validation, duplicate protection and the batch log | Q-12, Q-15, Q-21 | Send the sample file in Swagger. Send it again and confirm it's reported as a duplicate |
| **5. People & Loans pages** ✅ *done 2026-11-02* | People, Loans, Payment Terms pages with SSN masking and audit history | Phase 4 | Look up a loaded loan. Edit it. View its history |
| **6. Payments + interest** ✅ *built 2026-11-02; awaiting the business's worked examples* | Payment posting and reversal (interest → late fee → principal), daily actual/actual accrual job | Q-11, Q-13 | Check worked examples from the business against the system to the penny, including one that crosses a leap-year boundary |
| **6a. Settings, transaction journal and cash/non-cash** | SystemSetting table and Settings page (R-32). LoanTransaction journal written by loading, posting, reversing and accrual, including `RECALC` rows for backdating. End-of-day job: balance snapshot and cash/non-cash check. Reports menu with the Cash / Non-Cash report per lender, PDF and CSV, advice review ([09](09-reports.md)) | Q-82, Q-83, Q-84 | Post, backdate and reverse test payments; the next day's report balances with no advices. Change a balance directly in the database; the next report shows it as an advice |
| **6b. Payment schedule and payoff check** | Term steps as one monthly schedule (newest replaces, no gap over 2 months, due day can change). Payoff check on the Payment Terms page with suggested payment / number of payments, and a Check button. Loan loads make up or raise terms that don't pay off, with warnings. APR, amount financed, finance charge and total of payments saved on each term, marked for a Loan Repayment Disclosure ([02](02-data-model.md#payment-schedule-and-payoff-check-q-88)) | Q-88; Q-89 and Q-90 before disclosures are sent | Add a term that's too small: refused, with what would work. Add a second step on the 15th: the due day changes when payments reach it. Load a loan with no terms: it gets level terms |
| **6c. Payment codes** | Payment Codes page and table; posting with a code (principal, interest or late fees only, and whether it moves the due date), kept when reapplied ([02](02-data-model.md#paymentapplicationcode-q-91)) | Q-91 | Post a principal-only payment: the due date doesn't move. Reverse an earlier payment: it's still all principal. Post an interest-only payment bigger than the interest: refused |
| **7. Delinquency** | Nightly days-past-due job, late-schedule actions with one retry (Q-87), late fees from each bucket's **Assess late fee** box (Q-85) written to the journal, staff call queue, email/letter generation. Pages: the loan's Delinquency tab, Call Queue, Delinquency Actions | Q-32, Q-33, Q-34, Q-47, Q-48, Q-85, **Q-86**, Q-87 | Move a test loan's date forward and watch each step fire once at 10 / 15 / 20 / 30 days, a fee charged only where the box is ticked, and a bounced email retried once |
| **7a. Disclosure requests** | Staff ask for a disclosure on a loan; it's filled from a letter template and mailed (to the Q-48 folder) and/or emailed to the borrower. Needs from Phase 7 first: the Correspondence Templates page (PDF upload, field check), the letter filler, the email sender and the Email Server Settings page | Q-47, Q-48 path, Q-54, Q-69 – Q-71 | Request a disclosure for a test loan; find the filled PDF in the folder and the email in a test mailbox; see it on the loan's Generated Letters tab |
| **7b. ACH files** | *Setup fields done 2026-11-03* (lender NACHA tab, program pull date, loan source agency). Still to build: nightly ACH file builder (one file per lender, prenotes, balanced offset, File ID Modifier), files written to a folder, posting the debits as payments, staff entry of returns with return codes | Q-73 – Q-76 | Build a file for test loans and check it with a NACHA file validator and the bank's test process; enter an R01 return and see the payment reversed |
| **8. Credit reporting** | Monthly snapshot job, 24-month Payment History Profile, Metro 2 file builder | Q-30, Q-35–Q-38 | Check a generated file with the bureaus' Metro 2 format checker or test-file process |
| **9. Hardening + Google Cloud** | Application-level encryption with Cloud KMS, Secret Manager, container build, Cloud Run + Cloud SQL + Cloud Scheduler setup, logging, performance, user guide | Q-19, Q-52, Q-53, Q-54 | Security review. Test in the test environment |

**Test copy on helmsdev02** ✅ *built 2026-11-03*: the website as a Windows service with Windows sign-in, sharing
the development database and its encryption keys, so others can try each phase (see the README).

## How to work with me (Claude) on this

- Start each session with: *"Continue the Pegasus project, phase N."* I'll read
  `CLAUDE.md` and these docs to get back up to speed.
- When a business answer changes, tell me. I'll update the doc first, then the code.
- Before Phases 6–8, bring **worked examples** from the business: a loan, its payments, and the expected
  balances, late fees and credit status for each month. These are the best way to prove the math and
  reporting are right.
