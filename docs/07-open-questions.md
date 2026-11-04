# 07 — Open Questions

Answer what you can. "Unknown, ask <name>" is a fine answer. Items marked **🔴 blocking** must be
answered before the phase that needs them is built.

## Decided

| # | Question | Decision |
|---|----------|----------|
| Q-01 | Separate address and phone tables | ✅ Yes |
| Q-02 | LoanParty table instead of pointer columns | ✅ Yes |
| Q-03 | Variable rate header + dated entries | ✅ Yes |
| Q-04 | Extra fields proposed by Claude | ✅ All approved |
| Q-05 | Field permissions as one row per user and field | ✅ Yes |
| Q-06 | Which lender owns a loan | ✅ Both LoanProgram and Loan link to Lender |
| Q-07 | Account number vs loan number | ✅ Account number per person. Separate loan number per loan. Letters show both with role code `B` |
| Q-08 | Interest method | ✅ Simple daily interest, actual/actual (365, or 366 in leap years) |
| Q-09 | Payment order | ✅ Interest → late fees → principal |
| Q-10 | Late fees | ✅ Fixed or percentage rule on the program, plus a days-late schedule of actions. Actions are logged per loan |
| — | Loan status | ✅ `ACTIVE`, `PAIDOFF`, `CLOSED` |
| — | Credit reporting | ✅ Program flag. Lender stores Metro 2 header data. Loan keeps 24+ months of reported history |
| Q-22 | Development SQL Server | ✅ HELMSDEV02. Connect with the short name `helmsdev02`; the `.US.Nelnet.net` name doesn't resolve on Nelnet DNS |
| Q-25 | One lender per program? | ✅ Yes |
| Q-27 | Percentage late fee basis | ✅ Percent of the scheduled payment, with a minimum and maximum on the program |
| Q-28 | Who sends emails | ✅ This system, through one stored mail server |
| Q-29 | Interest rounding | ✅ Keep 6 decimals. Round to cents when a payment is applied |
| Q-31 | When is a month paid? | ✅ Program on-time percentage. Each multiple of the scheduled payment advances the next due date one month |
| Q-39 | Who assigns numbers | ✅ This system, counting from 1. Separate counters for people and loans |
| Q-40 | Letters | ✅ Staff create "hot-fielded" PDFs. The system fills the fields |
| Q-41 | Due date edge cases | ✅ The loan keeps a partial-payment amount, used only for advancing the due date. Money is always applied right away |
| Q-42 | Short months | ✅ Due days 1–28 only. A 29th/30th/31st moves to the 1st of the next month |
| Q-43 | Mail server per lender? | ✅ One shared server (servicer infrastructure) |
| Q-44 | Password vault | ✅ Assume yes. Database stores only the secret's name. Which vault: Q-47 |
| Q-45 | Late fee rounding | ✅ Nearest cent |
| Q-46 | Can the developer's Windows login create the database on HELMSDEV02? | ✅ Yes |
| Q-49 | Check digit on account and loan numbers | ✅ Yes. Account 10 digits, loan 8 digits |
| Q-50 | Does the partial payment reduce the amount past due? | ✅ Yes. $100 behind with $50 partial = $50 past due |
| Q-51 | Does the whole payment count toward advancing the due date? | ✅ Yes, the full payment amount, even the part that went to late fees |
| Q-20 | Hosting | ✅ Google Cloud. Sign-in through Microsoft Entra ID |
| Q-55 | Which lender Metro 2 fields must be filled in before a program can report? | ✅ Core fields (2026-11-02): identification number, reporter phone, program date and at least one bureau program ID. Reporter name and address fall back to the lender's own |
| Q-56 | Can a lender's code be changed after it's added? | ✅ No, locked once created (2026-11-02). The loan file refers to it |
| Q-57 | Can a variable rate schedule have gaps between entries? | ✅ No (2026-11-02). Entries must run back to back: no gaps and no overlaps |
| Q-58 | Where does a loan's interest rate come from? | ✅ Its loan program (2026-11-02). A fixed program holds a fixed rate; a variable program points to a rate schedule. Each loan copies these when it's loaded and keeps them: changing the program affects new loans only. The Loan Load API doesn't accept rate fields |
| Q-59 | Can staff type over a loan's balances and due dates? | ✅ No (2026-11-02). Principal, interest, late fees, original amount, due dates and past-due figures are view only. They change through payments, reversals and the nightly jobs; corrections will be recorded adjustments with a reason |
| Q-60 | How is daily interest recorded? | ✅ (2026-11-02) A **LoanDailyInterest** row per loan per day (balance, rate, days in the year, interest), so staff can show a borrower exactly how their interest was worked out. The nightly job's routine updates to a loan's accrued interest are recorded there instead of in the field-by-field audit log |
| Q-61 | Which days does a payment's interest cover? | ✅ (2026-11-02) A payment effective on day D pays interest through D − 1. Day D's interest is charged on the balance after the payment |
| Q-62 | How is interest rounded to cents when a payment is applied? | ✅ (2026-11-02) Half up ($12.345 → $12.35). The leftover fraction stays in `InterestAccrued` |
| Q-63 | What if a payment is more than the borrower owes? | ✅ (2026-11-02) Refused. Staff can post up to the payoff amount (principal + interest + late fees). Refunds are handled outside this system |
| Q-64 | Does paying in full change the status by itself? | ✅ (2026-11-02) Yes: PAIDOFF, with the closed date = the payment date. Reversing that payment puts the loan back to ACTIVE. Paid-off loans don't accrue interest |
| Q-66 | Freeform notes about a person | ✅ (2026-11-03) Staff can add notes to a person, optionally tied to one of that person's loans. Notes are permanent: never edited or deleted; a mistake is corrected with a new note. No categories for now |
| Q-67 | Help text on fields | ✅ (2026-11-03) Any field on any page can show a help bubble. The text is stored in the database and loaded by a SQL script (`db/field-help.sql`); there's no screen for editing it. Every input field gets text saying what it is, what's allowed, and what it's checked against ("edits and cross edits"). First version drafted from these documents and the save checks in the code, to be reviewed by the business |
| Q-18 | Are references people with SSNs? | ✅ (2026-11-03) SSN is optional on references |
| Q-26 | More loan statuses? | ✅ (2026-11-03) Add `CHARGEOFF`, `BANKRUPT`, `DECEASED`, `DISABILITY`, `FORGIVEN` and `PENDING`. What each one does is Q-77 |
| Q-30 | Does this system build the Metro 2 file? | ✅ (2026-11-03) Yes, it builds the file. Sending it to the bureaus is out of scope |
| Q-32 | Grace period: days late counted from? | ✅ (2026-11-03) From the due date itself; no grace period |
| Q-33 | Email / letter steps with no email or a returned address | ✅ (2026-11-03) Yes to both: skip an `EMAIL` step when there's no email address, and skip a `LETTER` step when the address is returned mail. When a letter can't be sent, send an email instead **and** add a staff call to the queue, so the address gets corrected |
| Q-34 | Can staff waive a late fee? | ✅ (2026-11-03) Yes, with its own permission. Waivers are recorded, with a reason, not edits to the balance |
| Q-35 | Credit reporting date | ✅ (2026-11-03) The credit reporting run is on the **1st of the month**. *Assumed: it reports each loan as of the end of the previous month; confirm* |
| Q-37 | Payment history from before loading? | ✅ (2026-11-03) No. Credit history starts when the loan is loaded |
| Q-80 | Keying loans in on a screen | ✅ (2026-11-03) A **Loan Entry** page, for test **and production** (R-30). Staff pick the agency from the active API keys, then fill in a form for one loan (borrower, optional cosigner, up to 3 references; one address and one phone each) or paste a batch in the API's JSON. It runs the API's own load, so the rules are identical. Allowed by one permission on the grid, *Loan Load Batch › Add new records*. Records are stamped with the staff member, not SYSTEM, so the audit shows who keyed each loan. *Assumed: no second-person approval before a keyed loan takes effect; confirm with the business* |
| Q-81 | The agency's own account number on a loan | ✅ (2026-11-04) Optional `sourceAccountNumber` on each loan in the Loan Load API (R-31). Loan level only. Unique within the agency. Shown on the loan page and available to letters. Not searchable for now |
| Q-82 | Where do changeable business decisions (like when the business day ends) live? | ✅ (2026-11-04) In a **SystemSetting** table, changed by administrators on a Settings page (R-32). Defaults are in code, so nothing is seeded |
| Q-83 | Reporting on posted money | ✅ (2026-11-04) A HELMS-style **cash / non-cash** report (R-33, [09](09-reports.md)): yesterday's balances + the day's transactions must equal today's balances, for principal, interest and late fees on every loan; anything else is an advice. An advice should never happen; when one does, staff review the loan to find out why. **One report per lender.** On screen under a new **Reports** menu heading, plus PDF and CSV, for anyone with the report's permission (R-34). **It looks back:** backdated changes show on the day they were posted, and past days' reports never change. Needs a new transaction journal and daily balance snapshot. Each advice stays open until someone records its cause and marks it reviewed; open advices show a warning on the Home page (approved 2026-11-04) |
| Q-78 | Identity theft marker on a person | ✅ (2026-11-03) Status `NONE` / `CLAIMED` / `CONFIRMED` / `NOTUPHELD`, with claimed date, decided date and who decided. Staff tick which of the person's loans it affects (a victim may also have a genuine loan). On affected loans, while `CLAIMED` or `CONFIRMED`: no late-schedule actions for that person (emails, letters, calls, late fees); ACH and payments carry on. Credit reporting: `CLAIMED` reports the account as disputed by the consumer; `CONFIRMED` stops reporting the person on that loan and sends the bureaus the deletion. Exact Metro 2 codes to be confirmed against the CDIA manual (Q-79) |

## Still open: Google Cloud and sign-in

| # | Question | Your answer |
|---|----------|-------------|
| Q-52 🔴 | **Entra ID app registration.** Ask Nelnet's identity / IAM team to register a web app "Pegasus" with redirect URI `https://<site>/signin-oidc` (plus `https://localhost:7238/signin-oidc` for testing). They give back a **Tenant ID** and **Client ID**. Needed before real sign-in; development sign-in works until then | |
| Q-53 🔴 | **Is the Google Cloud project Nelnet-managed and approved for this data?** The system will store SSNs and bank account numbers. Information Security must approve that before any real data goes there. A personal or sandbox project isn't suitable. Who owns the project, and which region? | |
| Q-54 | Does Nelnet's Google Cloud already connect to the corporate network (VPN / Interconnect)? It would need to for loan loads, file transfers (GoAnywhere) and the mail server | |

## Still open: business rules

| # | Question | Your answer |
|---|----------|-------------|
| Q-84 | **What time does the business day end?** Midnight Central, or an earlier cutoff (for example 5 pm), after which payments count for the next day? It's the `BusinessDayCutoff` setting (R-32), so it can change later; the default until answered is midnight. Needed before the end-of-day job runs for real (Phase 6a) | |
| Q-11 | **Variable rate:** is the schedule's rate the loan's full rate, or an index plus a margin per loan? How often does the loan's rate change: daily, monthly, or on a set date? | ✅ Full rate (2026-11-02): the schedule's rate is what's charged; there's no separate margin. A schedule change applies from the day the new entry starts: each day is charged at that day's rate |
| Q-12 | If a person loaded by the API already exists (same SSN), should their address/phone be updated or left as is? | ✅ Left as is (2026-11-02). The new loan is linked to the existing person; nothing about them changes |
| Q-13 | **ACH discount:** subtract it from the rate while the loan is on ACH and add it back if they leave ACH? | ✅ (2026-11-02) Loans arrive from the originating system **without** ACH details and on paper billing. Borrowers sign up for ACH later in this system. The lender's discount comes off the rate at sign-up and goes back on when they leave ACH; the loan remembers the discount it got (`AchRateDiscountApplied`), so exactly that amount is put back |
| Q-14 | Does a scholarship ever change back (requirements met later), or does a loan ever get forgiven? | |
| Q-77 | For each new loan status (`CHARGEOFF`, `BANKRUPT`, `DECEASED`, `DISABILITY`, `FORGIVEN`, `PENDING`): does interest keep accruing? Are payments still accepted? Do late-schedule actions and ACH debits stop? Is it credit reported, and with which Metro 2 account status? Can staff set it by hand, and from which statuses? | |
| Q-15 | Will the originating system ever send **updates** to a loan already loaded, or only new loans? | ✅ New loans only (2026-11-02). A resent loan is reported as `DUPLICATE` and nothing changes |
| Q-16 | When a loan is overpaid or paid off, what happens: refund, a credit balance, or the loan closes? | |

## Still open: letters and email

| # | Question | Your answer |
|---|----------|-------------|
| Q-47 | Ask Nelnet Information Security to confirm **Google Secret Manager** for passwords and **Google Cloud KMS** for the SSN/bank encryption key. Who sets up access? | |
| Q-48 | After a letter PDF is generated, where does it go: a network folder for staff to print, one combined daily PDF, or a file sent to a print/mail vendor? | ✅ (2026-11-03) A **network folder**; staff print and mail from it. *Still to confirm: the folder's path for each environment, and how the hosted site reaches a Nelnet network share from Google Cloud (Q-54)* |
| Q-68 | **Disclosure requests.** Staff can ask for a disclosure to be sent to a borrower | ✅ (2026-11-03) Staff pick any letter template marked as a disclosure. It's **mailed** (the filled PDF goes to the Q-48 folder) and/or **emailed** (PDF attached) to the borrower. See the questions below |
| Q-69 | For a disclosure request: can it go to a cosigner too, or only the borrower? If the primary address is marked returned/bad, should mailing be refused, or allowed with a warning? | |
| Q-70 | Is a disclosure filled and sent straight away when staff ask, or queued and sent with the nightly letters? | |
| Q-72 | NACHA files and loan source | ✅ (2026-11-03) Building ACH debit files is **in scope**; sending them to the bank isn't. Lender gets the NACHA settings (see the data model); constant and per-file fields aren't stored. Pull date is a **loan program** setting. Balanced file and prenotes are **lender** settings. Returns: staff reverse the payment with its return code (file import later). Each loan records its **source agency**, from the API key's agency code; source loan IDs are unique per agency |
| Q-73 | How do borrowers authorize ACH debits: signed form (PPD), online (WEB), or by phone (TEL)? NACHA requires the entry class to match, and TEL/WEB have extra rules (recorded consent, fraud screening) | |
| Q-74 | When a pull date falls on a weekend or bank holiday, is the borrower debited the banking day before, or after? (After could make the payment late.) Which holiday calendar: Federal Reserve? | |
| Q-75 | Is an ACH payment posted to the loan when the file is built, or on its effective entry date? (Proposed: posted with the effective entry date as the payment date, so interest is right; reversed if returned) | |
| Q-76 | After a return, does the borrower stay on ACH? (Common: R01 retried once or left for next month; R02/R03/R04 take them off ACH and put the rate discount back.) Is there a returned-payment fee? | |
| Q-71 | Which permission lets staff request a disclosure? (Proposed: "add" on a new Disclosure Request record, so it can be granted per user like everything else) | |

## Still open: credit reporting

| # | Question | Your answer |
|---|----------|-------------|
| Q-36 | Are cosigners reported (Metro 2 J1/J2 segments)? Which ECOA codes do the borrower and cosigner get? | |
| Q-38 | Who handles credit-report disputes (e-OSCAR)? Should this system record dispute status (Compliance Condition Code)? | |
| Q-79 | Identity theft in Metro 2: which codes mark a claimed account as disputed, and which delete a confirmed victim from an account (account status, ECOA code, compliance condition code)? To check against the CDIA Metro 2 manual with Compliance before credit reporting is built | |

## Still open: technical

| # | Question | Your answer |
|---|----------|-------------|
| Q-19 | Which regulations apply (for example GLBA, FCRA, state privacy law, TX record retention)? How long must records be kept? | |
| Q-21 | How will the originating system authenticate to the API: API key, client certificate, or OAuth? Who owns that system? | ✅ API key in the `X-Api-Key` header (2026-11-02). We define the API; the other system codes to it. Entra ID tokens can be added later without changing the data. *Still to confirm: who owns the calling system* |
| Q-23 | Expected volume: how many loans in total, and how many per load? | ✅ (2026-11-02) A few to a few hundred loans at first, possibly several thousand later. Batches are small |
| Q-65 | Which time zone decides "today" for the business (payment dates, the nightly interest run)? Assumed **US Central** (`America/Chicago`, setting `Business:TimeZone`) | |
| Q-24 | Is there a Nelnet standard UI library / style guide for internal apps that I should follow? | |
