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
| Q-85 | A borrower who stops paying: how often are late fees charged? | ✅ (2026-11-04) **Each loan program decides.** Every days-late bucket on the late schedule gets an **Assess late fee** checkbox, so a program can charge at 30, 60, 90… days, or only once. A bucket can also be **"Assess late fee only"** (the `LATEFEE` action): no email, call or letter. At most one fee per bucket |
| Q-87 | What happens when an action fails (email bounces, no answer)? | ✅ (2026-11-04) **Try again once.** If the retry fails too, it stays failed. *Tabled 2026-11-04, confirm before Phase 7: which outcomes count as failed (see 02, "Retrying")* |
| Q-35 | Credit reporting date | ✅ (2026-11-03) The credit reporting run is on the **1st of the month**. *Assumed: it reports each loan as of the end of the previous month; confirm* |
| Q-37 | Payment history from before loading? | ✅ (2026-11-03) No. Credit history starts when the loan is loaded |
| Q-80 | Keying loans in on a screen | ✅ (2026-11-03) A **Loan Entry** page, for test **and production** (R-30). Staff pick the agency from the active API keys, then fill in a form for one loan (borrower, optional cosigner, up to 3 references; one address and one phone each) or paste a batch in the API's JSON. It runs the API's own load, so the rules are identical. Allowed by one permission on the grid, *Loan Load Batch › Add new records*. Records are stamped with the staff member, not SYSTEM, so the audit shows who keyed each loan. *Assumed: no second-person approval before a keyed loan takes effect; confirm with the business* |
| Q-81 | The agency's own account number on a loan | ✅ (2026-11-04) Optional `sourceAccountNumber` on each loan in the Loan Load API (R-31). Loan level only. Unique within the agency. Shown on the loan page and available to letters. Not searchable for now |
| Q-82 | Where do changeable business decisions (like when the business day ends) live? | ✅ (2026-11-04) In a **SystemSetting** table, changed by administrators on a Settings page (R-32). Defaults are in code, so nothing is seeded |
| Q-83 | Reporting on posted money | ✅ (2026-11-04) A HELMS-style **cash / non-cash** report (R-33, [09](09-reports.md)): yesterday's balances + the day's transactions must equal today's balances, for principal, interest and late fees on every loan; anything else is an advice. An advice should never happen; when one does, staff review the loan to find out why. **One report per lender.** On screen under a new **Reports** menu heading, plus PDF and CSV, for anyone with the report's permission (R-34). **It looks back:** backdated changes show on the day they were posted, and past days' reports never change. Needs a new transaction journal and daily balance snapshot. Each advice stays open until someone records its cause and marks it reviewed; open advices show a warning on the Home page (approved 2026-11-04) |
| Q-88 | Must payment terms pay off the loan? | ✅ (2026-11-04) **Yes** (R-35 – R-37, see 02 "Payment schedule and payoff check"). Like HELMS's repayment calculator (SLOLRCAL), but payment by payment: each payment is made on its due date, interest charged day by day, applied interest → late fees → principal, no new late fees, at the loan's current rate (the ACH rate if on ACH). **The last payment may be smaller.** Terms that don't pay off **aren't saved**; the user sees the payment and the number of payments that would pay it off. Paying off early is only a **warning**. **Several term steps:** a term runs monthly until the next term's first due date, so a future-dated term means "pay the current amount until the month before". **No more than 2 months between payments**, so a due date can be moved. The **newest term replaces** older ones starting on or after its first due date. The program's **maximum term limits the payments left** across all steps. **Loan loads:** terms are optional; missing ones are made up (maximum term, level payment rounded up to the cent, at least the program minimum, fewer payments if the minimum is higher); terms that don't pay off are accepted with the **payment raised** (same number of payments) and a warning in the response; the first due date is still interest start + the program's `DaysToFirstPayment`. **Every change of terms creates a Loan Repayment Disclosure**, sent in the **nightly** letter run, with the APR worked out and saved when the terms are saved. *Assumed, confirm:* a loan that's behind is assumed to pay its missed payments today; the 2-month rule is checked between steps only, not against a loan's current next due date |
| Q-91 | Payments that go only to principal, only interest or only late fees | ✅ (2026-11-04) A **Payment Codes** control table (R-38). Each code applies the money the **standard** way, or all to **principal**, **interest** or **late fees**, and has a **moves the due date** flag: only payments with it move the due date. The payment keeps its code's method and flag, so a reapplied payment (after a backdate or reversal) is applied the same way. A single-balance payment **more than that balance is refused**, also when reapplying. **Anyone who can post payments can use every code.** The four methods are enough for now |
| Q-92 | Servicemembers Civil Relief Act (SCRA) | ✅ (2026-11-04) The 6% cap (50 U.S.C. § 3937) is applied **when the servicemember asks** (written notice and a copy of orders, up to 180 days after service ends), not from DMDC matching. It covers service that began **after the loan open date** (before that it was a scholarship, not a loan). **Only the borrower** qualifies, not a cosigner. During the benefit **only late fees stop**; the late-schedule emails, calls and letters carry on. **No lawsuits** today, so the default-judgment affidavit isn't needed. *Still to settle before building: Q-93, Q-94* |
| Q-96 | A borrower with several loans: one combined payment | ✅ (2026-11-05) **Billing groups** (R-39 – R-41, see 02 "BillingGroup"). A group holds one payment method, bank account and due day. Its loans have the **same borrower and lender** (each lender has its own ACH file) and must have the **same due day to join**; a loan on another day has its terms changed first. One ACH debit for the group: the total of its loans' scheduled payments. Staff can **post one payment to a group**; it's split by each loan's scheduled payment ÷ the group's total, shown before posting. **Leftover cents go to the loan with the largest scheduled payment.** A share bigger than its loan's payoff **pays that loan off and the rest is split over the others**; a payment bigger than the whole group's payoff is refused. Each piece is an ordinary payment on its loan; the group payment is reversed as a whole. Also confirmed (2026-11-05): the loans' programs must have the **same ACH pull day**; terms that change a grouped loan's due day are **refused until it leaves the group**; a loan that's behind still gets **only its proportional share** (staff can post to it on its own) |
| Q-97 | Monthly bills | ✅ (2026-11-05) In scope (R-42 – R-45, see 02 "BillingStatement"), from the staff-made template `docs/samples/InstallmentBillTemplate.pdf`. **Everyone is billed**, ACH borrowers too (marked as an automatic debit). **One bill per billing group**, otherwise one per loan. Made **21 days before the due date** by default, a **loan program setting**. **Total due = past due + current installment + unpaid late fees**; a **paid-ahead** borrower still gets a bill showing $0.00 due. The payment summary covers activity **since the previous bill**. **Lender** gets a payment mailing address, website, bill reference code and bill template; **bill messages** are a table per lender (optionally per program) with start and end dates. Bills are **mailed** through the print folder (Q-48); email later |
| Q-98 | Monthly bill details | ✅ (2026-11-05) (a) The template now has a **loan number** column (`Bill.Loans.LoanN.LoanNumber`); the account number prints with the role code, `0000012345-B`. The Seq, First Disb. and page-2 loan history sections were taken out of the template, so no first disbursement date is stored. (b) **More than 8 loans: the bill page is used twice**, for loans 1–8 and 9–16, then the information page (page 1 of 3, 2 of 3, 3 of 3). A billing group holds **at most 16 loans**. The template needs page-number fields for this (02, "Bill template fields"). (c) A **returned-mail** or missing address: the bill is made but `HELD` from the print folder, and a staff call is queued |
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
| Q-86 🔴 | *Tabled 2026-11-04; answer before Phase 7.* **Rolling delinquency.** A payment moves the due date forward a month but the borrower is still behind. That's a new missed due date, so today's rule starts the late schedule over, including the 10-day email. Should it start over, or carry on from where the loan was (no repeat email, next bucket by total days late)? How did HELMS handle it? Needed before Phase 7 | |
| Q-93 | **SCRA (Q-92) details.** (a) Interest above 6% is forgiven back to the date active duty began, and the monthly payment is lowered by that amount: should Pegasus make the new payment term itself (through the payoff check, which also sends the repayment disclosure), or should staff enter it? (b) Late fees charged during the service period before the request arrived: refunded/waived automatically? (c) What proof is accepted: orders only, or also a DMDC certificate staff look up on the SCRA website? (d) Today's programs charge 5.125%, under 6%: the cap only matters if a rate is above 6% (for example a variable rate rising). Still record every request, so late fees stop? | |
| Q-94 | **Military Lending Act (Q-92: it applies).** The MLA (10 U.S.C. § 987) covers credit extended to active-duty members and their dependents *at the time the loan is made*: a 36% cap on the "MAPR", required disclosures, and no mandatory arbitration, prepayment penalty or required allotment. For these loans, is the loan made when the scholarship converts (the loan open date)? Who checks covered-borrower status then and gives the MLA disclosures: the agency before it sends the loan, or Pegasus? Should Pegasus record the MLA check result on each loan? Compliance to confirm | |
| Q-95 | **Cash / non-cash additions.** (a) The loan and borrower counts: all of the lender's loans, only active ones at the end of the period, or only ones with activity? Borrowers only, or cosigners too? (b) Is the month view a calendar month? | |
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
| Q-89 | **Loan Repayment Disclosure** (Q-88): which letter template is it? Does a brand-new loan (loaded or keyed in) get one, or only later term changes? Does it go to the cosigner too? Is it mailed, emailed, or both? Until answered, every saved term is marked `PENDING` and nothing is sent (the letter run is Phase 7a) | |
| Q-90 | **APR on the disclosure:** Compliance to confirm the method: Regulation Z Appendix J actuarial method, monthly unit period, amount financed = everything owed when the terms are saved (principal + interest + late fees), finance charge = total of payments − amount financed. For a change of terms on an existing loan, is a new APR disclosure what's wanted, or a different notice? | |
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
