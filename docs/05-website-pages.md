# 05 — Website Pages

There is one page per table, as requested. Each page has the same layout:

- **Search / list view:** a grid with filters, paging and sorting. Columns the user has `N` on are not shown.
- **Detail view:** a form. `U` fields can be edited, `I` fields are read-only and `N` fields are hidden.
- **Save** sends only the fields that changed. The server checks permissions again (see 03).
- **History** tab: the audit trail for the record.

| Page | Search by | Notes |
|------|-----------|-------|
| People | Account number, last name, first name, SSN (last 4 or all 9 digits), DOB | Addresses and phones are sub-grids on the person detail. A full SSN is matched by its one-way fingerprint, so no SSN is decrypted to search. A Loans tab lists the loans the person is on and their role, with an "identity theft affects this loan" tick box per loan (Q-78). The Details tab has an Identity theft section, and an open or confirmed claim shows as a warning next to the person's name and on the Loans page People tab. A Notes tab lists the person's notes, newest first, with a box to add one, optionally tied to one of their loans (Q-66). Viewing needs `I` on Person Note › Note Text; adding needs Person Note `_Create` |
| Lenders | Code, name | Metro 2 reporting fields on their own tab. ✅ (Q-97) A **Billing** tab: payment mailing address, website, bill reference code and bill template (the repayment disclosure template moved to the loan program, 2026-11-17) |
| Loan Programs | Loan type code, name | Late fee rule (with a lifetime maximum per loan, Q-113), minimum past due amount (Q-111), credit reporting flag. ✅ (Q-89) A **Repayment disclosure** section: the program's disclosure template (2026-11-17) and two text boxes printed on it. The late schedule (days late → action) is a sub-grid. ⚠ (Q-137, Q-139, planned) A **Fees** section: for the returned-payment fee and the skip tracing fee, an on/off box (off by default), an amount and a maximum |
| Loans | Loan number, source loan ID, borrower account number / name, status | Detail shows source agency, source loan ID and source account number (R-31, view only), lender, status, borrower, cosigner and reference links, current payment term, most recent payments, days past due. Balances and due dates are view only (Q-59). An ACH tab signs the borrower up for ACH or takes them off it (Q-13). A Notes tab shows the person notes tied to this loan (read-only; they're added on the People page) ✅ (2026-11-19) A **Timeline** tab (beside History) lists the loan's milestone events, newest first (R-83 – R-85, Q-136; docs/02 "LoanEvent"). ⚠ (Q-138, planned) The balances show **late fees, returned-payment fees and skip-tracing fees separately**, and a **Charge skip tracing fee** action asks for a note and is refused for an SCRA or identity theft borrower (R-87). |
| Loan Entry ✅ (Q-80) | — | Keys in new loans as if an agency sent them through the Loan Load API (R-30). Pick the agency (an active API key), then either fill in the **One loan** form (loan, payment term, borrower, optional cosigner, up to 3 references; one address and one phone per person, more can be added on the People page) or **Paste JSON** (a batch in the API's format, [04](04-loan-load-api.md)). Shows each loan's result: loaded with its loan and account numbers, duplicate, or rejected with the problems. In the menu only for users with *Loan Load Batch › Add new records* |
| Delinquency Actions | Loan number, action, status, date range | Also a tab on the Loan page. Read-only, except staff record call outcomes  ✅ (2026-11-18, Q-150) Built: `/delinquency-actions` lists every email, call and letter the late schedule made (filters: loan number, action, status, dates; newest 500) and the **Delinquency** tab of the Loans page shows a loan's own. The two lists are read-only. ✅ (2026-11-18, Q-151) The loan's Delinquency tab also lists its **late fees**, with **Waive** (amount and reason; needs Loan Late Fee Waiver › Add new records) and **Undo** (needs Is Reversed = U) ✅ (2026-11-18, Q-152) It also holds the loan's **SCRA benefit** (Starts, Ends, Request arrived, Note; needs Loan Scra Benefit › Add new records; End Date and Is Cancelled = U to end or cancel): no late fee for a payment due during it |
| Call Queue | — | Pending `CALL` actions, oldest first. Staff open the loan, call, and record the outcome  ✅ (2026-11-18, Q-150) Built: `/call-queue`, menu Call Queue. Shows the borrower's and cosigner's phone numbers, days and amount past due and tries; staff record **Spoke with the borrower / Left a message / No answer / Bad number** (needs Delinquency Action › Status and Outcome = U). No answer returns once, the next night; a bad number does not. Calls on identity-theft loans are left out |
| Credit Report History | Loan number, reporting month | Also a tab on the Loan page. Read-only: shows the 24-month payment history profile |
| Metro 2 Files | Lender, reporting month | List of built files and their status |
| Correspondence Templates | Code, channel | ✅ (Q-97, Q-89) First version built for bills and the repayment disclosure, as **Bill and Letter Templates**: pick what it's **Used for** (monthly bill or repayment disclosure), upload a hot-fielded PDF (the `Bill.*` names), see which optional fields it lacks, switch templates on and off. Phase 7 adds emails (subject and body with `{merge fields}`) and letters. The page lists the fields it found and flags unknown ones. "Preview with a sample loan" button  ✅ (2026-11-18, Q-149) A third **Used for**, **Late letter** (channel `N`, field names `AccountNumber`, `LoanNumber` and so on), is what a late schedule's **Send letter** step uses. **Email Templates** (`/email-templates`, menu: Email Templates, same page permission) writes the plain-text emails of **Send email** steps: subject and text with `{merge fields}`, unknown names refused, version goes up when the wording changes |
| Generated Letters | Loan number, account number, date, print status | Also a tab on the Loan page. Open or download the filled PDF |
| Email Server Settings *(admin only)* ✅ | — | One record (page `/email-server`, left menu: Administration › Email server). Password box can only be typed into, never displayed: it is stored encrypted, or in test and production it is the *name* of the password in the vault. A saved password is used first. "Send test email" button sends one message with the saved settings (MailKit). Changes show in the Control record updates report 
| Payment Terms | Loan ID | Also reachable from the Loan page. ✅ (Q-88) Shows each term as Current, Replaced or neither, with its APR and disclosure status. **Check** runs the payoff check without saving; **Add** / **Save** refuse terms that don't pay off and say what would. The current term is set by the system. ✅ (R-97) **Plan reduced payments** takes several steps (payment, number of payments, first due date) together, shows the **rest** Pegasus works out (the program's maximum minus the payments already counted), and saves all of them in one go with one repayment disclosure; a reduced step may be below the program's minimum |
| Variable Rates | Label | Entries are a sub-grid. The page warns if date ranges overlap |
| Payments | Loan ID, date range | Payments are reversed, never edited or deleted. ✅ (Q-91) An optional **Applied as** choice picks a payment code; blank is standard. The grid shows each payment's code. ✅ (Q-137, built 2026-11-19) **Reversing** a payment asks for a **reason** (Returned, Error, Other); **Returned** offers the returned-payment fee when the program has it on, and staff confirm it |
| Billing Groups (Q-96) | Group number (with the borrower's account), borrower account number / name | A group's borrower, lender, due day, payment method and bank account (masked, with Reveal). A sub-grid lists its loans with each one's billed amount (or scheduled payment when there is no bill) and share of the total; **Add loan** lists the borrower's other active loans with the lender, with the reason any can't join (another due day or ACH pull day, the group is full); a loan in another group is moved. **Move to a new group** puts a loan in a group of its own; **Add loan** moves one of the borrower's other loans in (Q-106). Groups are found by borrower account and group number (50–74). The Loans page's ACH tab shows a grouped loan's group with a link. A group payment is posted on the Payments page (below) |
| Payments: post to a billing group (Q-96) | — | On the Payments page, **Post to billing group** takes one amount, date, source and optional payment code, then shows the split per loan (share, interest, late fees, principal, new due date) before **Post**. The grid shows a group payment's pieces together; reversing one reverses the whole group payment |
| Billing Statements (Q-97) | Account number, loan number, lender, billed date range, print status | The monthly bills. Download the PDF, mark printed or mailed, **Re-make** a bill. Search by print status HELD for the bills waiting on an address fix. The Loans page's Payments tab links to a loan's bills |
| Bill Messages (Q-97) | Lender, program, active on a date | Title, body, lender, optional program, start and end dates. The page warns when two messages for the same lender and program overlap |
| Repayment Disclosures (Q-89) | Account number, loan number, lender, made date range, status | The Loan Repayment Disclosures: reason (new loans, changed terms, staff request), amount financed, APR, status. Download the PDF, mark printed or mailed. Search by status HELD for the ones waiting on an address fix, REQUESTED for the ones tonight's run makes. The Loans page's **Payment terms** tab links here and has **Ask for a repayment disclosure** (needs *Repayment Disclosure › Add new records*) |
| Payment Codes ✅ (Q-91) | — | The payment application codes: code, description, applied to (standard, principal only, interest only, late fees only), moves the due date, active. The code and what it's applied to can't change once added; a code that's been used can't be deleted, only switched off |
| Deferment Types ✅ (R-81, built 2026-11-18) | — | The control table of deferment types: code, description, needs special permission, days before the end that repayment terms and the disclosure are made, active. The code can't change once added; a type loans have used can't be deleted, only switched off. Loan Programs gets a **Deferment** section: the types the program allows, the one new loans start in, and the default deferment months |
| Reports › Deferred loans ✅ (Q-131, built 2026-11-18) | — | Every loan in an open deferment: borrower, program, type, repayment start, principal, interest owed, and what it waits for (terms not made, pending terms with the disclosure queued or sent, terms needing review). Loans needing attention first |
| Settings *(admin only)* (R-32) | — | The system settings (02, "SystemSetting"): each with its description, current value and default. Changes are checked against the setting's type and recorded in the history |
| API Clients *(admin only)* (Q-101) | — | The API keys: name, agency, first characters, last used, and the four switches (load loans, view accounts, update contact, change ACH) with a Save button per row. Add a key (shown once), switch one off (with a confirm step). Replaces the command line for day-to-day use |
| Reports › Cash / Non-Cash (R-33, R-55) | Lender, business date | Summary, advices and loan detail for one lender and day, PDF and CSV downloads, marking advices reviewed. See [09-reports.md](09-reports.md) |
| SCRA Checks (R-58 – R-60) | Check number | Make a request file for DMDC, download it, load the return, see each check's military matches and problems, PDF and CSV. See [02](02-data-model.md#scra-check-with-the-department-of-defense--q-105-r-58--r-60) |
| Reports › Bills Made (R-56) | Billed date, lender (or all) | The bills made that day: summary by lender and type, each bill with its loans, PDF and CSV downloads. See [09-reports.md](09-reports.md) |
| Reports › Disclosures Made (R-61) | Disclosure date, lender (or all) | The Loan Repayment Disclosures made that day: summary by lender and reason, each disclosure with its loans and Truth in Lending figures, staff requests still waiting, PDF and CSV downloads. See [09-reports.md](09-reports.md) |
| Reports › User activity (R-62 – R-66) | Business day, sort (user or borrower; user or kind of record for control and security) | Five menu entries, one page: **Financial updates**, **Demographic updates**, **Other updates**, **Control record updates**, **Security changes** (admins only). Summary by user, then each change with old and new values; PDF and CSV downloads. See [09-reports.md](09-reports.md) |
| Reports › Delinquent loans (R-67) | Lender, loan type, days late, sort | Past-due loans, most late first: aging summary, then borrower, loan type, payment info and last delinquency contact; PDF and CSV downloads. See [09-reports.md](09-reports.md) |
| Users *(admin only)* | AD login, name | Permission grid: rows = fields grouped by page, columns = N / I / U. "Apply template" button |

## Navigation

Left-hand menu with the pages above. A page the user has no visible fields on is left out of the menu.
✅ (2026-11-19) The menu is a **tree**: **Home** and **Help** at the top, then groups that open and close, each a button (`aria-expanded`) that works with
the keyboard. A group is hidden when the user can see none of its pages, and the group holding the page on screen is always open:
- **Servicing**: People, Loans, Payment Terms, Payments, Loan Entry, SCRA Checks
- **Billing**: Billing Groups, Billing Statements, Repayment Disclosures
- **Collections**: Call Queue, Delinquency Actions
- **Reports** (R-34): each report is shown only to people with its permission
- **Controls**: Lenders, Loan Programs, Variable Rates, Payment Codes, Deferment Types, Bill Messages, Correspondence Templates, Email Templates
- **Administration** (administrators only): Users, Permission templates, Settings, Email server, API clients

The group names are the author's proposal and are easy to change (`NavMenu.razor`).
The top bar shows the signed-in user.

## Help: how-to guides ✅ (2026-11-05)

- **One guide per page**, written for staff: what the page is for, what you need first, numbered *How to…* steps
  using the page's own button and label text, and *Good to know*. Each has one screenshot of the page with sample
  data.
- **Where:** a **How to use this page** link next to every page's title opens its guide; **Help** in the left menu
  (shown to everyone, under Home) lists them all by section.
- **PDF:** each guide has **Download PDF**; the Help page has **Download all guides as one PDF**, a handbook with a
  contents page.
- **Source:** Markdown files in `docs/help` (pictures in `docs/help/images`), kept in the repo and reviewed like
  code. The site ships a copy; a developer's PC reads `docs/help` directly. When a page changes, its guide is
  updated in the same change, and its picture re-captured (README, "How-to guides"). A test checks every guide
  exists, renders, and makes a PDF.
- Screenshots use sample data only (a throwaway database), never real borrower data.
- **Videos (2026-11-06, first one: Lenders):** a guide can have a narrated walk-through video
  (`docs/help/videos/<guide>.mp4`), shown at the top of its Help page, under the title. A pointer and yellow
  outline show each thing on the page while a caption explains it and a computer voice reads the caption, so it
  works with the sound off too. Recorded by `tools/UiCheck` with sample data only (README, "Walk-through videos"),
  so a changed page is re-recorded instead of re-filmed. Videos aren't in the PDFs and are hidden when printing.

## ACH files, returns and notifications of change ✅ (R-109 – R-116, built 2026-11-20)
- **ACH Files** (menu: Billing): per lender, the debit files built and the bank files loaded, newest 100, each with its details (a debit file's entries by loan or billing group and trace number, never a bank number; a bank file's counts of reversed, unmatched and review returns). **Download a copy** of a debit file needs **Ach File › Content** (and marks it downloaded). **Load a bank file by hand** needs **Ach File › Add new records** and the reversal permissions.
- **ACH Exceptions** (menu: Billing): everything that needs a person, **oldest first**, each with its age in days: returns to look at (no matching debit, a different amount, a review code), **notifications of change** (apply or reject), debits that couldn't be posted, and files with a problem (a refused bank file, a debit file that couldn't be written to the outbound folder). Each is marked handled with a note (**Resolved Date**), and leaves the list.
- **ACH Return Rules** (menu: Controls): what happens after each return code (retry, stop ACH, review, none), whether the returned payment fee is charged, and the retries. A code is fixed once added.
- Each has a how-to guide (`ach-files`, `ach-exceptions`, `ach-return-rules`). Every page, tab and form state passes `tools/UiCheck a11y` (R-99); the scan has an `ach` step that adds sample files, returns and notices to its throwaway database.

## Job runs and the status light ✅ (R-126 – R-131, built 2026-12-01)
- **Controls › Job Runs** (or Reports): the recorded runs of the scheduled jobs, filtered by job, result, dates and *not yet reviewed*; **Show** opens a run's summary, output and hook output; **Mark reviewed** (a note is required) for one run or all unreviewed runs shown. Guide `job-runs`.
- **The status light**, on every page, under the login name in the top right, for people who can view Job Runs: a coloured dot with a word and a symbol (**OK**, **Warning**, **Error**), opening Job Runs.
- Every page, tab and form state passes `tools/UiCheck a11y` before it counts as done (R-99); the light is on every page, so every scan covers it.

## Job schedule ✅ (R-132 – R-138, built 2026-12-01)
- **Controls › Job Schedule**: each job, what it does, **when** it runs (daily at a time, or every N minutes), **on/off**, the **next run**, the **last result**; change the time or interval, turn a job on or off, **Run now**. It warns (without blocking) when the nightly jobs are out of order or an essential one is off, and says when the heartbeat has stopped. Guide `job-schedule`.
- Every page, tab and form state passes `tools/UiCheck a11y` before it counts as done (R-99).

## Forgiveness ✅ (R-117 – R-125, decided 2026-11-30, nothing built)
- **Forgiveness Query** (✅ built 2026-11-30, Servicing menu, guide `forgiveness-query`; *Save as a batch* built too): filters (loan type, interest rate, activity status, academic period, balance from and to), the columns of R-121, **Export to CSV** and **Save as a batch**.
- **Forgiveness Batches** (✅ built 2026-11-30, guide `forgiveness-batches`; the nightly posting and Reverse are built): saved and submitted batches, a preview before **Submit** (a permission of its own), each batch's loans and what became of them, and **Reverse**.
- **Loan Programs**: the forgiveness method, whether the academic period is required, and the refund and stop settings. **Loans**: the academic period start and end. **Payment Codes**: the *Is forgiveness* tick.
- Each has a how-to guide, and every page, tab and form state passes `tools/UiCheck a11y` before it counts as done (R-99).

## Service obligation (teaching fellowship, medical or other service) ⚠ (R-100 – R-108, proposed 2026-11-20, nothing built)
- **Decided 2026-12-01:** the method is called **Service obligation** (not "Teaching service"), each program names its own service, and the **Service tab has an *Enter months of service* button** with a required note: the months are a manual update, kept as a list of entries (docs/02 `ServiceCreditEntry`). Employment periods show only where the program turns on *Track employment*.
- **Loan Programs**: a *Service obligation* section: the funding-years table (1→3, 2→4, 3→5), the critical-needs years, the grace months (12 and 6) and the three templates (Completed letter, Not completed letter, Employment Verification form).
- **Loans › Service tab**: the years owed and credited, the employment periods (add, verify), the EPP updates, **Record EPP status**, **Convert to loan**, **Stop loan for service** and **Record refund paid**.
- **Reports › Service Obligations**: who is owed a verification, who is near a deadline, who has converted (PDF and CSV).
- Every new page, tab and form state passes `tools/UiCheck a11y` before it counts as done (R-99).

## Look and feel

Plain internal business app: readable, keyboard friendly, works with screen readers (WCAG 2.1 AA).

**Accessibility check (2026-11-03).** Every page and tab (28 screens) was scanned in Chrome with axe-core 4.10
against WCAG 2.1 A and AA: no failures. A keyboard walk-through found a visible focus outline on every stop.
Fixed at the same time: tabs follow the WAI-ARIA tabs pattern (one Tab stop, Left / Right arrows, a named
tab panel); required fields are announced as "required", not just shown with *; Esc closes a help bubble.
Automated tools find only part of the problems, so before go-live: test with a screen reader (NVDA or
JAWS), at 200% zoom, and with Windows high-contrast mode. Re-run the scan after page changes.

**Accessibility check, repeatable (2026-11-18; R-99).** The scan is now a command, `UiCheck a11y`, that finds every page from the `@page` lines in
`src/Sls.Web` (so a new page is covered automatically) and scans each page, each of its tabs, and the state after each "Add a ..." button, with
axe-core 4.10.2 against WCAG 2.1 A and AA. It first proves it can fail (axe must flag a known-bad page) and exits with 1 on any violation. First run: 45
pages, 68 scans, **no violations**; 8 items axe can't decide, to check by hand (text-area contrast, empty-table headers, the help video's captions, which are
burned into the picture). Run it before every release and after any page change.

**Help bubbles (Q-67).** Every input field shows a **?** next to its label, explaining what it is, what's
allowed and what it's checked against. It shows on hover, and while the field has keyboard focus; screen
readers read it with the label. The text comes from the FieldHelp table, loaded by
`db/field-help.sql`, so it can change without a release. A field without text shows no **?**.

**Loan Programs: rate shown.** The list's Rate column shows the rate with the type ("Fixed 5.125%",
"Variable 5.125%": today's rate from the schedule). Under a variable program's schedule box, the page
shows the rate a loan loaded today would start at, or warns that no entry covers today.
