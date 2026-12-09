# 02 — Data Model

Target database: **SQL Server**. Every table also has these **standard columns**, which are not repeated below:

| Column | Type | Notes |
|--------|------|-------|
| `CreatedAtUtc` | datetime2 | Set on insert |
| `CreatedByUserId` | int FK → AppUser | |
| `UpdatedAtUtc` | datetime2 | "Date last updated" |
| `UpdatedByUserId` | int FK → AppUser | "Id of user that last updated" |
| `RowVersion` | rowversion | Stops two users from overwriting each other's changes without knowing |

> ✅ = decided by the business. ⚠ = proposed, waiting for approval in [07-open-questions.md](07-open-questions.md).

---

## Person

Holds borrowers, cosigners and references. A person's role on a loan is stored on **LoanParty**, because
the same person could be a borrower on one loan and a cosigner on another.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `PersonId` | int identity PK | ✔ | |
| `AccountNumber` | char(10) | ✔ | ✅ Unique. **One per person.** Assigned by this system. See [Number assignment](#number-assignment) |
| `FirstName` | nvarchar(50) | ✔ | |
| `MiddleInitial` | nchar(1) | | |
| `LastName` | nvarchar(50) | ✔ | |
| `GenerationCode` | char(1) | | ✅ Jr / Sr / II / III… Metro 2 reports it, and it helps the bureaus match people |
| `DateOfBirth` | date | | |
| `Ssn` | varbinary (encrypted) | | 9 digits. Stored encrypted |
| `SsnHmac` | varbinary(32) | | One-way hash of the SSN. Unique. Lets the loan load find an existing person by SSN without decrypting anyone's SSN (same approach as HELMS-Modern) |
| `SsnLast4` | char(4) | | Used for search and masked display |
| `DriverLicenseNumber` | varbinary (encrypted) | | |
| `DriverLicenseState` | char(2) | | ✅ A license number is only meaningful with its issuing state |
| `Email` | nvarchar(254) | | |
| `IdentityTheftStatus` | varchar(10) | ✔ | ✅ (Q-78) `NONE` (default), `CLAIMED` (the person says they're a victim; being investigated), `CONFIRMED`, `NOTUPHELD` |
| `IdentityTheftClaimedDate` | date | | When the claim was made. Required unless `NONE`; can't be in the future |
| `IdentityTheftDecidedDate` | date | | When it was confirmed or not upheld. Required for those two, blank otherwise; not before the claimed date or in the future |
| `IdentityTheftDecidedByUserId` | int FK → AppUser | | Who confirmed it or found it not upheld. Set by the system when the status changes to one of those |
| `ScraStatus` | varchar(12) | ✔ | ✅ (R-92, 2026-11-17; values and how it is set are Q-143) The person's SCRA status. Proposed values `NONE` (default), `ACTIVE_DUTY`, `CALL_UP`, `ENDED`. Information only: **it doesn't start the SCRA benefit on a loan** (Q-92, Q-105) |
| `ScraStartDate` | date | | ✅ (R-92) When the status began. Required unless `NONE` |
| `ScraEndDate` | date | | ✅ (R-92) When it ended. Empty = still in effect (Q-143d). Not before the start date. The migration fills all three from each person's latest saved DMDC result (`ScraCheckPerson`, Q-143f) |

### Identity theft ✅ (Q-78)

- Set on the person; staff tick which of their loans it affects (`LoanParty.IdentityTheftAffected`). A victim
  may also have a genuine loan of their own, so it never applies to all their loans automatically.
- The rules below apply to an affected loan only while the status is `CLAIMED` or `CONFIRMED`. `NOTUPHELD`
  keeps the history; the loan is treated normally again.
- **Collection** (built with Phase 7): no late-schedule actions for that person on the loan: no late emails,
  letters or calls, and no late fees. ACH debits and payments carry on.
- **Credit reporting** (built with Phase 8): `CLAIMED` reports the account as disputed by the consumer.
  `CONFIRMED` stops reporting the person on that loan and sends the bureaus the deletion. The exact Metro 2
  codes are Q-79.
- Details of the claim go in a person note (Q-66). Every change is in the History tab.

### Number assignment

✅ **This system assigns both numbers, counting up from 1.** They come from two SQL Server *sequences*: one
for people and one for loans. The two counters are separate, so loan `0000001` can belong to account
`000000002`.

| Number | Format ✅ | First values |
|--------|-------------------------|--------------|
| Person account number | 9-digit counter + 1 check digit = **10 digits** | `0000000018`, `0000000026`, `0000000034` |
| Loan number | 7-digit counter + 1 check digit = **8 digits** | `00000018`, `00000026`, `00000034` |

- **Check digit:** the last digit is calculated from the others (the Luhn method, the one credit cards use).
  If staff mistype or swap two digits, the system spots it straight away, instead of opening the wrong
  account. This also keeps the account number at the **10 digits** in the original requirement.
- **Different lengths:** an account number (10 digits) can't be confused with a loan number (8 digits).
- **Gaps are normal:** if a load fails partway through, a number may be skipped. Numbers are never reused.
- Cosigners and references get account numbers too, because every person has one.

### PersonAddress ✅
A person can have several addresses, each with its own returned-mail code.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `PersonAddressId` | int identity PK | ✔ | |
| `PersonId` | int FK | ✔ | |
| `AddressType` | varchar(10) | ✔ | `MAILING`, `PERMANENT`, `OTHER` |
| `CountryCode` | char(2) | ✔ | ISO 3166-1 alpha-2 (`US`, `CA`, `MX`…) |
| `AddressLine1` | nvarchar(100) | ✔ | |
| `AddressLine2` | nvarchar(100) | | |
| `AddressLine3` | nvarchar(100) | | Non-US addresses often need a third line |
| `City` | nvarchar(60) | ✔ | City / locality / town |
| `StateProvince` | nvarchar(60) | | US: required 2-letter state. Non-US: province/region/county, optional |
| `PostalCode` | nvarchar(20) | | US: required ZIP `12345` or `12345-6789`. Non-US: free-form |
| `ReturnedMailCode` | varchar(10) | ✔ | `NONE`, `RETURNED`, `BAD`. Default `NONE` |
| `ReturnedMailDate` | date | | |
| `IsPrimary` | bit | ✔ | Exactly one primary address per person |

### PersonPhone ✅
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `PersonPhoneId` | int identity PK | ✔ | |
| `PersonId` | int FK | ✔ | |
| `PhoneNumber` | varchar(20) | ✔ | Stored in E.164 format, e.g. `+14025551234` |
| `PhoneType` | char(1) | ✔ | `M` Mobile, `H` Home, `W` Work |
| `IsPrimary` | bit | ✔ | |

### PersonNote ✅ (Q-66)
Freeform notes staff write about a person: calls, emails, anything worth remembering.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `PersonNoteId` | int identity PK | ✔ | |
| `PersonId` | int FK | ✔ | |
| `LoanId` | int FK → Loan | | Optional. Must be a loan the person is on (any role). The note then also shows on that loan |
| `NoteText` | nvarchar(4000) | ✔ | Trimmed. Line breaks are kept |

- **Permanent.** A note is never edited or deleted. To correct one, staff add a new note.
- Who wrote it and when are the standard `CreatedByUserId` and `CreatedAtUtc` columns.
- Shown newest first, in the business time zone (Q-65).

---

## Lender

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LenderId` | int identity PK | ✔ | |
| `LenderCode` | varchar(10) | ✔ | Unique. ✅ Can't be changed once added (Q-56): loan files refer to it. Letters, digits, `-` and `_` only: it's part of the print file names (security check, 2026-11-06) |
| `LenderName` | nvarchar(100) | ✔ | |
| `CountryCode` … `PostalCode` | — | | Same address columns as PersonAddress (lines 1–3, city, state/province, postal code) |
| `StaffContactPhone` | varchar(20) | | Contact phone for lending staff |
| `BorrowerCallCenterPhone` | varchar(20) | | Printed on bills as the customer service phone |
| `PaymentAddressLine1` … `PaymentPostalCode` | — | | ✅ (Q-97) Where borrowers mail payments, printed on bills. Same address columns (country, lines 1–3, city, state/province, postal code). Needed before the lender's first bill |
| `Website` | varchar(200) | | ✅ (Q-97) Printed on bills. An `https://` address |
| `BillReferenceCode` | varchar(30) | | ✅ (Q-97) Printed in the bill's *Reference / Routing Code* box, for example a lockbox or payment processing code |
| `BillTemplateCode` | varchar(20) FK | | ✅ (Q-97) → CorrespondenceTemplate (a bill template, channel `B`). Needed before the lender's first bill |
| `AchRoutingNumber` | char(9) | | ABA routing number, checksum validated |
| `AchAccountNumber` | varbinary (encrypted) | | |
| `AchRateDiscount` | decimal(9,6) | ✔ | Interest-rate reduction for ACH borrowers, e.g. `0.250000` = 0.25%. `0` = no discount |
| `GoverningStateBasis` | char(1) | ✔ | ⚠ (Q-117, proposed 2026-11-12) Which state's rules apply to this lender's loans: `O` the state the loan **originated** in, `R` the borrower's **residence** state now, `S` the **stricter** of the two. Default `S` until Compliance answers. See [State rules](#staterule-q-117) |

In the agency model (GrantPro sends a scholarship that turned into a loan), the state agency that bought GrantPro
**is the Lender** here. One agency, one lender; the agency's own state is that lender's address state, but the
state whose law governs a loan is chosen by `GoverningStateBasis`, not assumed.

### Lender: Metro 2 credit reporting fields ✅
Used to build the **Header Record** of the Metro 2 file, and the furnisher ID on each account record.
⚠ **Open (R-90, Q-141):** the business asks whether these belong at an **overall level** instead, or an overall
record plus lender-specific ones only where they differ. Until it is answered they stay on the Lender, one set per lender.
They're required only if the lender has at least one program that reports to the credit bureaus.

| Column | Type | Metro 2 field | Notes |
|--------|------|---------------|-------|
| `Metro2EquifaxProgramId` | varchar(10) | Header: Equifax Program Identifier | Assigned by Equifax |
| `Metro2ExperianProgramId` | varchar(5) | Header: Experian Program Identifier | Assigned by Experian |
| `Metro2TransUnionProgramId` | varchar(10) | Header: TransUnion Program Identifier | Assigned by TransUnion |
| `Metro2InnovisProgramId` | varchar(10) | Header: Innovis Program Identifier | Assigned by Innovis |
| `Metro2ReporterName` | nvarchar(40) | Header: Reporter Name | Defaults to `LenderName` |
| `Metro2ReporterAddress` | nvarchar(96) | Header: Reporter Address | Single line. Defaults to the lender address |
| `Metro2ReporterPhone` | char(10) | Header: Reporter Telephone Number | 10 digits, no punctuation |
| `Metro2IdentificationNumber` | varchar(20) | Base Segment: Identification Number | The furnisher's ID, printed on every account record |
| `Metro2ProgramDate` | date | Header: Program Date | Date the lender started reporting |
| `Metro2ProgramRevisionDate` | date | Header: Program Revision Date | Date the reporting was last changed |

Software vendor name and version (also header fields) are system settings, not lender data. The cycle number
and activity date are calculated each time a file is built.

### Lender: NACHA (ACH file) fields ✅ (R-24 – R-26)
Used to build the lender's ACH debit files. Text fields hold NACHA's allowed characters only: capital letters,
digits, spaces and `& - . , / ( ) '` (letters are capitalised on save). All are needed before the lender's
first file is built; the file builder lists any that are missing.

| Column | Type | NACHA field | Notes |
|--------|------|-------------|-------|
| `AchImmediateDestination` | char(9) | File Header: Immediate Destination | The receiving bank's routing number, check-digit validated. Written with a leading space (10 positions) |
| `AchImmediateDestinationName` | varchar(23) | File Header: Immediate Destination Name | |
| `AchImmediateOrigin` | varchar(10) | File Header: Immediate Origin | As the bank gives it: 9 digits, or 10 characters such as `1` + tax ID. Shorter values are padded with leading spaces |
| `AchImmediateOriginName` | varchar(23) | File Header: Immediate Origin Name | |
| `AchOriginatingDfiId` | char(8) | Batch Header: Originating DFI Identification | 8 digits. Usually the first 8 digits of the destination routing number |
| `AchCompanyName` | varchar(16) | Batch Header: Company Name | **16** characters (NACHA's limit; HELMS allowed 20) |
| `AchCompanyId` | varchar(10) | Batch Header: Company Identification | |
| `AchCompanyEntryDescription` | varchar(10) | Batch Header: Company Entry Description | Shows on the borrower's bank statement, e.g. `LOAN PYMT` |
| `AchCompanyDiscretionaryData` | varchar(20) | Batch Header: Company Discretionary Data | Optional |
| `AchServiceClassCode` | char(3) | Batch Header: Service Class Code | `200` mixed, `220` credits only, `225` debits only. Default `225`. A balanced file has a credit, so it must be `200` |
| `AchStandardEntryClass` | char(3) | Batch Header: Standard Entry Class | `PPD` (signed authorization, default), `WEB` (online), `TEL` (phone). Which one is right depends on how borrowers authorize debits (Q-73) |
| `AchBalancedFile` | bit | — | Add an offsetting credit to the lender's `AchRoutingNumber` / `AchAccountNumber`, which must then be filled in. Default no |
| `AchSendPrenotes` | bit | — | Send a $0 prenote before a borrower's first real debit. Default no |
| `AchPrenoteWaitDays` | tinyint | — | Banking days between the prenote and the first real debit. At least 3 (NACHA). Default 3 |

Not stored, because they're fixed or worked out per file: Priority Code (`01`), Format Code (`1`), Originator
Status Code (`1`), File ID Modifier (`A` for the day's first file, then `B`, `C`…), file creation date and time,
effective entry date. HELMS's detail-record "Literal" isn't carried over.

---

## LoanProgram

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanTypeCode` | varchar(10) PK | ✔ | Can't be changed once added |
| `LoanProgramName` | nvarchar(100) | ✔ | |
| `LenderId` | int FK | ✔ | ✅ The lender that owns this program. Can't be changed once added (loans point at the program and lender together) |
| `MinimumPaymentAmount` | decimal(19,2) | ✔ | |
| `MaximumRepaymentTermMonths` | int | ✔ | |
| `RateType` | char(1) | ✔ | `F` Fixed, `V` Variable |
| `FixedInterestRate` | decimal(9,6) | `F` only | ✅ Annual rate as a percent, e.g. `5.125000`. Required for a fixed program, empty for a variable one (Q-58) |
| `VariableRateScheduleId` | uniqueidentifier FK | `V` only | ✅ The rate schedule a variable program uses. Required for a variable program, empty for a fixed one (Q-58) |
| `ZeroRateAllowed` | bit | ✔ | Whether the program's rate may be 0% |
| `DaysToFirstPayment` | int | ✔ | Days after interest start date that the first payment is scheduled |
| `LoadsDeferred` | bit | ✔ | ⚠ Replaced 2026-11-18 by `LoadsIntoDefermentTypeCode` (one deferment type or empty) and the allowed-types list, see "Deferment types per loan program". Original: whether loans of this program **load in a deferred status**. Default 0. A deferred loan has **no payment terms and no repayment disclosure, and no payment is required**; only interest accrues until its **repayment trigger date**. See [Deferred loans](#deferred-loans-r-76-2026-11-16). Can be changed for new loans only: a loan already loaded keeps the status it got |
| `LateFeeType` | char(1) | ✔ | ✅ `F` fixed dollar amount, `P` percentage of the **installment base** (the scheduled payment, less any positive `PartialPaymentAmount` for the oldest missed installment, Q-113), `N` no late fee. One fee per **missed installment**, see LoanLateFee |
| `LateFeeValue` | decimal(19,6) | ✔ | ✅ Dollar amount when `F` (e.g. `15.000000`); percent when `P` (e.g. `5.000000` = 5%) |
| `LateFeeMinimum` | decimal(19,2) | | ✅ The fee is never less than this. Mainly for `P` fees |
| `LateFeeMaximum` | decimal(19,2) | | ✅ The fee is never more than this. Must be ≥ minimum |
| `LateFeeLifetimeMaximum` | decimal(19,2) | | ✅ (Q-113a) The most late fees the program may ever charge on **one loan**. Empty = no cap. The loan's late fees **counted toward the cap** are `LateFeeAssessed − LateFeeWaived` (Q-34, built 2026-11-18). When a new fee would take that figure over the cap, the fee is cut to what's left, and no fee is charged once nothing is left. **A waived fee frees up room** (decided 2026-11-10): with a $100 cap and $99 counted, the next fee is cut to $1; if that fee is later waived because it should never have been charged, that $1 can be charged again if warranted. Must be ≥ `LateFeeMaximum` when both are set |
| `MinimumPastDueAmount` | decimal(19,2) | ✔ | ✅ (Q-111) Late-schedule actions and late fees start only when the loan's `AmountPastDue` is **above** this. Default 0.00 (any amount). At or below it the loan counts as not delinquent: steps are re-armed (see LoanDelinquencyAction) and `DateOfFirstDelinquency` is cleared. Can't be negative |
| `OnTimePaymentPercent` | decimal(9,6) | ✔ | ✅ Share of the scheduled payment that counts as paying a month, e.g. `90.000000` = a payment of at least 90% advances the due date. See [Due date rules](#due-date-rules) |
| `AchDebitDaysBeforeDue` | tinyint | ✔ | ✅ (R-25) When ACH borrowers are debited: `0` on the due date, or this many days before it (at most 15). Default 0. What happens when that day isn't a banking day is Q-74 |
| `BillDaysBeforeDue` | tinyint | ✔ | ✅ (Q-97) How many days before each due date its bill is made: 1 to 25. Default 21. See [Monthly bills](#billingstatement-q-97) |
| `DisclosureTemplateCode` | varchar(20) FK | | ✅ (Q-89, **moved from Lender to the program 2026-11-17**: two programs of one lender can need different legal wording) → CorrespondenceTemplate (a letter template, channel `L`, using the `TILA.*` field names). Needed before the program's first [repayment disclosure](#repaymentdisclosure-q-89). The migration copied each lender's old template onto all of its programs. The **bill** template stays on the Lender |
| `ForgivenessFormTemplateCode` | varchar(20) FK | | ⚠ (R-94 – R-96, proposed 2026-11-17, Q-146) → CorrespondenceTemplate (a letter template, channel `L`): the program's **forgiveness application form** (the sample is the federal PSLF form). **Empty = this program has no form**: nothing is sent and a staff request is refused. Not built until Q-146 is answered |
| `DaysToDefault` | int | | ⚠ (R-98, proposed 2026-11-18, Q-148 d1) **Days past due before a loan of this program is in default.** Empty = the program never defaults. Set on the Loan Programs page. Each program has its own number (users) |
| `DefaultLetterTemplateCode` | varchar(20) FK | | ⚠ (R-98, proposed 2026-11-18, Q-148 d1) → CorrespondenceTemplate (Letter channel). The **default letter** sent when a loan goes into default (users: "a special letter would be needed at default"). Empty = no letter. Like the disclosure template, a staff-made PDF form |
| `SendForgivenessFormYearly` | bit | ✔ | ⚠ (R-95, proposed, Q-146) Default 0. Whether the form is also sent to the program's borrowers every year. Needs a form chosen above. The month and who qualifies are Q-146c |
| `DisclosureRepaymentTerms` | nvarchar(1000) | | ✅ (Q-89) Printed in the repayment disclosure's *Additional repayment terms* box |
| `DisclosureNotices` | nvarchar(2000) | | ✅ (Q-89) Printed in the repayment disclosure's *Additional loan information / notices* box |
| `ReportToCreditBureaus` | bit | ✔ | ✅ Whether loans of this type go in the Metro 2 file |
| `Metro2PortfolioType` | char(1) | | `I` installment. Required when reporting |
| `Metro2AccountType` | char(2) | | e.g. `12` education loan. Required when reporting |

### LoanProgramDelinquencyStep ✅
The program's **late schedule**: what to do when a loan is a given number of days late.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `DelinquencyStepId` | int identity PK | ✔ | |
| `LoanTypeCode` | varchar(10) FK | ✔ | |
| `DaysLate` | int | ✔ | e.g. 10, 15, 20, 30 |
| `ActionCode` | varchar(10) | ✔ | `EMAIL`, `CALL`, `LETTER`, `LATEFEE` |
| `TemplateCode` | varchar(20) | | Which email or letter template to use, for `EMAIL` / `LETTER` |
| `AssessLateFee` | bit | ✔ | ✅ (Q-85, changed by Q-113 on 2026-11-13) Marks the **fee step**: a missed installment is charged the program's late fee once its own days late reach this step's `DaysLate` (e.g. 30). **At most one step per program** can have it ticked ⚠ (Q-126b): the fee is charged **once per missed installment**, not once per bucket, so a second tick could only repeat it. See LoanLateFee |
| `IsActive` | bit | ✔ | |

Unique on (`LoanTypeCode`, `DaysLate`, `ActionCode`). Example:

| DaysLate | ActionCode | Done by |
|----------|------------|---------|
| 10 | EMAIL | System, automatically |
| 15 | CALL | Staff. Appears in the call work queue until completed |
| 20 | LETTER | System, automatically |
| 30 | LATEFEE | System, automatically. Charges the program's late fee |

✅ (Q-85, 2026-11-04) A bucket can contact the borrower, contact them **and** charge the fee, or **only** charge
the fee:

| Step | Effect |
|------|--------|
| `EMAIL` / `CALL` / `LETTER`, box not ticked | Contact only |
| `EMAIL` / `CALL` / `LETTER`, box ticked | Contact and charge the late fee |
| `LATEFEE` (shown as "Assess late fee only") | Charge the late fee, no contact. Its box is always ticked |

✅ (Q-113, 2026-11-13) **The fee is per missed installment, not per bucket.** Whichever step carries the fee, a
given installment (one due date) is charged **once**, and the next fee comes only when the **next** installment
is deemed late. The contact steps keep the rolling rule of Q-86; the fee does not, because it is tracked per
installment in LoanLateFee.

---

## VariableRateSchedule ✅ (header) and VariableRateEntry (detail)

**VariableRateSchedule**
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `VariableRateScheduleId` | uniqueidentifier PK | ✔ | The GUID a variable program, and each loan loaded under it, points to |
| `Label` | nvarchar(50) | ✔ | Variable interest type label, e.g. "SOFR 30-day + 2%" |

**VariableRateEntry**
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `VariableRateEntryId` | int identity PK | ✔ | |
| `VariableRateScheduleId` | uniqueidentifier FK | ✔ | |
| `StartDate` | date | ✔ | |
| `EndDate` | date | | Null = open-ended (current rate) |
| `Rate` | decimal(9,6) | ✔ | Annual rate as a percent, e.g. `5.125000` |

Rule ✅ (Q-57): entries within a schedule must run back to back, with no overlaps and no gaps. Each entry
starts the day after the previous one ends. Only the last entry can be open-ended. A schedule and its entries
are saved together, so ending the current rate and adding the next one is a single change.

---

## Loan

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanId` | int identity PK | ✔ | Internal key |
| `LoanNumber` | char(8) | ✔ | ✅ Unique. Assigned by this system (see [Number assignment](#number-assignment)). Printed on letters next to the person's account number |
| `SourceAgencyCode` | varchar(10) | ✔ | ✅ (R-29) The agency that sent the loan: the `AgencyCode` of the API key it arrived with. Fixed once loaded |
| `SourceLoanId` | varchar(50) | ✔ | ✅ The loan's ID on the originating system. Unique **within its agency** (`SourceAgencyCode`, `SourceLoanId`), so two agencies can use the same ID. Prevents the same loan being loaded twice |
| `SourceAccountNumber` | varchar(50) | | ✅ (R-31) Optional. The account number the agency's system uses for this loan. When given, unique **within its agency** (`SourceAgencyCode`, `SourceAccountNumber`; a filtered index, so many loans can leave it blank). A loan whose number is already on another of the agency's loans is rejected. Fixed once loaded. Printable on letters as `SourceAccountNumber` |
| `LenderId` | int FK | ✔ | ✅ Always equals the program's lender (one lender per program). The database enforces this |
| `OriginationState` | char(2) | | ⚠ (Q-117, proposed) The US state the scholarship or grant originated in, sent by the agency with the load (a new optional field in [04](04-loan-load-api.md)). Fixed once loaded. Empty is allowed; the rules then fall back to the borrower's residence state and then to the lender and system defaults |
| `LoanTypeCode` | varchar(10) FK | ✔ | → LoanProgram |
| `LoanStatus` | varchar(10) | ✔ | ✅ `ACTIVE`, `PAIDOFF`, `CLOSED` (see Q-26 for more). ✅ (R-76) **`DEFERRED`**: loaded by a program with `LoadsDeferred`; becomes `ACTIVE` when its terms are generated on the trigger date |
| `RepaymentTriggerDate` | date | | ✅ (R-77, 2026-11-16) On a `DEFERRED` loan, the date repayment terms are to be generated. Where it comes from, and what happens that day, is Q-131. Empty on every other loan once terms exist (kept for history) |
| `LoanStatusDate` | date | ✔ | Date the status last changed |
| `OriginalPrincipalAmount` | decimal(19,2) | ✔ | Amount converted to a loan. Metro 2 "Highest Credit / Original Loan Amount" |
| `LoanOpenDate` | date | ✔ | Date the scholarship converted to a loan. Metro 2 "Date Opened" |
| `LoanClosedDate` | date | | Metro 2 "Date Closed" |
| `PrincipalBalance` | decimal(19,2) | ✔ | |
| `InterestStartDate` | date | ✔ | |
| `RateType` | char(1) | ✔ | `F` / `V`. ✅ Copied from the program when the loan is loaded (Q-58) |
| `CurrentInterestRate` | decimal(9,6) | ✔ | Effective rate after any ACH discount (Q-13: loans load on paper billing; the discount starts when the borrower signs up for ACH). ✅ At load: the program's fixed rate, or its schedule's rate on the interest start date (Q-58) |
| `VariableRateScheduleId` | uniqueidentifier FK | | Required when `RateType = V`. ✅ Copied from the program at load and kept: a later change to the program affects new loans only (Q-58) |
| `InterestAccrued` | decimal(19,2) | ✔ | Unpaid accrued interest. ✅ In cents: the sum of the rounded daily interest (Q-29) |
| `InterestPaid` | decimal(19,2) | ✔ | Total interest paid to date |
| `LastAccrualDate` | date | | ✅ The last day interest was accrued through |
| `DateLastPaid` | date | | |
| `LateFeeAssessed` | decimal(19,2) | ✔ | Total late fees charged |
| `LateFeePaid` | decimal(19,2) | ✔ | Total late fees paid |
| `LateFeeWaived` | decimal(19,2) | ✔ | ✅ (Q-34, Q-113) Total late fees waived by staff (built 2026-11-18). Default 0. The loan's **late fee balance** is `LateFeeAssessed − LateFeePaid − LateFeeWaived`. Changes only through a `FEEWAIVE` journal row, never typed in |
| `ReturnedFeeAssessed` / `ReturnedFeePaid` / `ReturnedFeeWaived` | decimal(19,2) | ✔ | ✅ (Q-138, R-86) The returned-payment fee balance, separate from late fees: assessed − paid − waived. Default 0. See [LoanFee](#loanfee-fees-other-than-late-fees-r-86--r-88-answered-2026-11-19-q-137--q-139) |
| `SkipTraceFeeAssessed` / `SkipTraceFeePaid` / `SkipTraceFeeWaived` | decimal(19,2) | ✔ | ✅ (Q-138, R-87) The skip tracing fee balance, the same way. Default 0 |
| `NextPaymentDueDate` | date | ✔ | ✅ The date the late schedule is measured from. Moves forward as payments are applied (see [Due date rules](#due-date-rules)). ✅ (R-76) **Empty on a `DEFERRED` loan** (nothing is due, so it is never late); set when the terms are generated |
| `PaymentDueDay` | tinyint | ✔ | ✅ (Empty on a `DEFERRED` loan, like `NextPaymentDueDate`.) Day of month payments are due. **1–28 only.** A first due date that lands on the 29th, 30th or 31st moves to the 1st of the next month, and every later payment is due on the 1st. ✅ (Q-88) Always the day of `NextPaymentDueDate`, so it changes when the loan reaches a payment term on a different day |
| `PartialPaymentAmount` | decimal(19,2) | ✔ | ✅ Money paid toward the *next* month that isn't enough yet to advance the due date. **Used only for advancing the due date.** The money itself has already been applied to the loan. Default 0 |
| `DaysPastDue` | int | ✔ | Recalculated nightly: today − `NextPaymentDueDate` if that date has passed, otherwise 0 |
| `AmountPastDue` | decimal(19,2) | ✔ | Number of due dates passed but not satisfied × scheduled payment, minus `PartialPaymentAmount` ✅ |
| `DateOfFirstDelinquency` | date | | ✅ (Q-86) Metro 2 field. Set by the nightly job the first night `DaysPastDue` is **30 or more** (as HELMS does, so it is the night the loan was first seen, not the missed due date; see Q-114). Cleared when the loan is no longer delinquent: nothing past due, `DaysPastDue` below the program's first late-schedule step, or the balance is paid. Not cleared by a payment that only moves the due date while the loan is still behind |
| `CurrentPaymentTermId` | int FK | | → PaymentTerm. ✅ (Q-88) Set by the system, not staff: the term that `NextPaymentDueDate` falls in (see [Payment schedule](#payment-schedule-and-payoff-check-q-88)) |
| `PaymentMethod` | char(1) | ✔ | `A` ACH, `P` Paper bill |
| `AchRoutingNumber` | char(9) | | Required when `PaymentMethod = A` |
| `AchAccountNumber` | varbinary (encrypted) | | Required when `PaymentMethod = A` |
| `AchAccountType` | char(1) | ✔ | ✅ (2026-11-20) `C` checking (default) or `S` savings: decides the ACH entry's transaction code, 27 or 37. Set with the bank details (Loans page, billing group, or the API's optional `accountType`) |
| `AchRateDiscountApplied` | decimal(9,6) | ✔ | ✅ The ACH discount taken off `CurrentInterestRate` when the borrower signed up for ACH (Q-13). Put back, and reset to 0, when they leave ACH. Default 0 |
| `BillingGroupId` | int FK | | ✅ (Q-96, Q-106) → BillingGroup. **Every active loan is in a group**, put there automatically when it's loaded (see [Billing groups](#billinggroup-q-96)); empty only briefly, until the nightly billing job assigns it. A loan alone in its group is billed on its own. While the group has other loans, the loan's `PaymentMethod` and ACH details come from the group |

The standard columns (`CreatedAtUtc`, `UpdatedAtUtc`, `UpdatedByUserId`) cover "date created", "date last
updated" and "id of user that last updated loan".

### LoanParty ✅
Links a loan to its borrower, cosigner and references.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanPartyId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `PersonId` | int FK | ✔ | |
| `Role` | char(1) | ✔ | `B` Borrower, `C` Cosigner, `R` Reference. This is the code printed on letters |
| `Sequence` | tinyint | ✔ | 1 for borrower/cosigner; 1–3 for references |
| `Metro2EcoaCode` | char(1) | | How this person is responsible for the debt, for credit reporting. Borrower and cosigner only |
| `IdentityTheftAffected` | bit | ✔ | ✅ (Q-78) The person's identity theft claim covers this loan. Default no. Only has an effect while the person's status is `CLAIMED` or `CONFIRMED` |

Rules enforced by the database: exactly one borrower, at most one cosigner, at most three references per loan.

---

## StateRule ⚠ (Q-117, proposed 2026-11-12)

Values that differ by state law, such as the days a borrower has to cure a missed payment. HELMS kept these on
the lender and on a guarantor record (the state's guarantee agency); Pegasus has no guarantors, so a rule table
keyed by state replaces that second level. States change their lending laws without warning, so every value is
**dated** and new laws are new rows, not code changes.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `StateRuleId` | int identity PK | ✔ | |
| `StateCode` | char(2) | | The US state (or territory) the value is for. Empty on a lender-level row |
| `LenderId` | int FK | | The lender the value is for. Empty on a state-level row. **Exactly one** of `StateCode` and `LenderId` is filled |
| `SettingKey` | varchar(50) | ✔ | Which rule, e.g. `RightToCureDays`. The list of keys, each one's type, its default and which direction is **stricter** are defined in code (as for [SystemSetting](#systemsetting-r-32-q-82)) |
| `Value` | nvarchar(200) | ✔ | Stored as text, checked against the setting's type when saved |
| `EffectiveFrom` | date | ✔ | First day the value applies |
| `EffectiveTo` | date | | Last day it applies; empty = until replaced. Two rows for the same state (or lender) and key can't overlap |
| `Note` | nvarchar(200) | | The law or ruling it comes from |

**Which value a loan uses**, for a setting and a day, first match wins:

1. The state row for the loan's **governing state** (below) in force that day.
2. The lender's own row in force that day.
3. The system default for the setting, defined in code.

**Governing state** comes from the lender's `GoverningStateBasis`: `O` the loan's `OriginationState`; `R` the
primary address state of the borrower **on the day the action runs** (so it follows a move); `S` the stricter
of the two, found by looking both up and taking the one the setting calls stricter. Each setting states its own direction, and Compliance confirms it
(for example, whether a longer or a shorter cure period is the stricter one for the borrower's protection). A
missing state is skipped. Everything is decided in one place, so changing the basis is a setting change and needs
no schema change.

A letter or fee that used a state rule records which rule it used (the `StateRuleId`, or "lender", or "default")
and the value, on its `GeneratedLetter` or journal row, so a later question ("why did this borrower get 15
days?") can be answered after the law changes.

| Setting | Type | Default | Meaning |
|---------|------|---------|---------|
| `RightToCureDays` | number of days | ⚠ (Q-112) the shortest period any state requires, from Compliance | The cure period printed on, and used to time, the Right to Cure letter. The default applies to every borrower unless a state or lender row replaces it |

Staff edit these on a **State Rules** page (administrators, with the audit history); the page is built with
Phase 7.

## PaymentTerm

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `PaymentTermId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `ExpectedPaymentAmount` | decimal(19,2) | ✔ | Must be at least the program's minimum payment |
| `NumberOfPayments` | int | ✔ | Cannot exceed the program's maximum term |
| `EffectiveDate` | date | ✔ | ✅ When this set of terms was agreed. The first payment due date can't be before it. A new term on the page defaults to today, or to the loan's next due date if that has passed (Q-100) |
| `FirstPaymentDueDate` | date | ✔ | ✅ Defaults to interest start date + program `DaysToFirstPayment`. Day 1–28. Decides where the term fits in the schedule |
| `AnnualPercentageRate` | decimal(9,6) | | ✅ (Q-88) The APR printed on the repayment disclosure, worked out when the term is saved (below). Empty on terms saved before 2026-11-04 |
| `AmountFinanced` | decimal(19,2) | | ✅ (Q-88) What the borrower owed when the term was saved: principal + interest + late fees |
| `FinanceCharge` | decimal(19,2) | | ✅ (Q-88) The interest the schedule will charge: `TotalOfPayments − AmountFinanced` |
| `TotalOfPayments` | decimal(19,2) | | ✅ (Q-88) Every remaining payment in the schedule, including the smaller last one |
| `NumberOfPaymentsLeft` | int | | ✅ (Q-88) How many payments the schedule takes to pay the loan off |
| `FinalPaymentAmount` | decimal(19,2) | | ✅ (Q-88) The last payment, which can be smaller than the others |
| `FinalPaymentDueDate` | date | | ✅ (Q-88) When the last payment is due |
| `DisclosureStatus` | varchar(10) | | ✅ (Q-88) `PENDING` when saved: the nightly letter run sends a Loan Repayment Disclosure and sets `SENT` (Q-89, [RepaymentDisclosure](#repaymentdisclosure-q-89)). Empty on terms saved before 2026-11-04 |
| `IsReducedPayment` | bit | ✔ | ✅ (R-97, 2026-11-17) Default 0. Set on the steps of a **reduced-payment plan** the borrower asked for (below). Such a step may be **below the program's minimum payment** for staff whose permission on this field is U (✅ 2026-11-17; the field is the setting). The worked-out rest at the end of a plan is **not** marked reduced |

The last seven columns describe the **whole remaining schedule** (every step, not only this term) as it was
when this term was saved, so a disclosure prints exactly what was agreed. They're set by the system, never by
staff.

### Payment schedule and payoff check ✅ (Q-88)

A loan's terms are steps in **one monthly schedule**. Each term pays its amount every month from its first
payment due date, for its number of payments, **or until the month before the next term starts**, whichever
comes first. That's how a future-dated term works: the current amount is paid until the month before the new
one starts. It's also how a due date is moved. For example, $50 from 2026-01-01 for 120 payments, then a new
term of $51 from 2026-11-15 for 110 payments: the first term stops after 10 payments (Jan–Oct, on the 1st),
and the schedule carries on from Nov 15, on the 15th. There's never more than one payment in a month.

- **The newest term wins.** A term added later replaces any older term that starts in the same month as it
  or later. Replaced terms stay on the loan, shown as *Replaced*, for the record. So steps are added in date
  order.
- **Moving the next due date.** If saving a term takes the loan's next due date off the schedule (Nov 1 in
  the example, when the new term is added before then), the next due date moves to the schedule's next date
  (Nov 15). It only ever moves later, and by less than a month.
- **No gaps.** Between the last payment of one step and the first payment of the next there can't be more
  than **2 months**. A due date can move later by up to a month this way.
- **Program limits.** Each term's payment is at least the program's minimum (except the steps of a
  reduced-payment plan, below). ✅ (R-97, 2026-11-17) **The program's maximum term is for the life of the loan**:
  every payment on the schedule, the ones already due and the ones to come, across every step, can't be more than
  it. (Until 2026-11-17 only the payments left from the next due date were counted.)
- **The current term** (`Loan.CurrentPaymentTermId`) is the step the loan's next due date falls in. The
  system keeps it up to date as payments move the due date; staff don't pick it.

**The payoff check.** Terms that don't pay off the loan can't be saved. Each time terms are saved (on the
Payment Terms page, or by a loan load), the system plays the schedule forward:

1. Start from what the borrower owes now: principal, accrued interest and late fees. A new loan starts from
   its principal on the interest start date.
2. Each payment is made **exactly on its due date**. Interest is charged day by day up to the day before
   (actual/actual, as the real loan is). Then the payment pays late fees, then interest, then principal, as
   a real payment does.
3. **No new late fees** are assumed. The rate is the loan's current rate, which already includes the ACH
   discount for a borrower on ACH. A variable rate is assumed to stay where it is today.
4. Payments due before today (a loan that's behind) are assumed paid today.
5. The schedule pays off if everything owed is $0.00 after its last payment. **The last payment may be
   smaller** than the others.

What the staff member sees:

- **Doesn't pay off:** not saved. The message says how much would still be owed, and what would pay it
  off: the payment that clears it in the same number of payments (the last step's payment is raised), and the
  number of payments it takes at the payment entered (the last step gets longer). They can use either, or
  add another step.
- **Pays off early** (fewer payments than scheduled): saved, with a warning saying after how many payments
  and when the loan pays off.

**APR and the disclosure.** When terms are saved, the system also works out the schedule's APR, amount
financed, finance charge and total of payments, and saves them on the term with `DisclosureStatus = PENDING`.
The nightly letter run sends the **Loan Repayment Disclosure** for every pending term (✅ Q-89, see [RepaymentDisclosure](#repaymentdisclosure-q-89)). The
APR uses the U.S. actuarial method (Regulation Z, Appendix J): the rate, per month, at which the scheduled
payments add up to the amount financed, with odd days in a first period counted as fractions of a 30-day
month. *To confirm with Compliance (Q-90).*

### Reduced-payment plans ✅ (R-97, 2026-11-17)

A borrower can ask to pay less for a while. Entering the steps one at a time can't work, because each save must
pay the loan off by itself. So the Payment Terms page takes the **steps together** and works out the rest.

**Example.** A loan is $100 for 120 payments from 2026-01-01, all paid on time; it's November 2026. The borrower
asks for $75 for 12 payments from 2027-01-01, then $90 for 12 payments from 2028-01-01. Staff enter those two
steps. Pegasus:

1. Adds each step as a term marked `IsReducedPayment`. As always, a newer term cuts the older one short, so the
   original $100 term now ends with the December 2026 payment (12 payments in 2026).
2. Counts the payments so far in the schedule: 12 + 12 + 12 = **36**.
3. Adds a final **rest** term starting the month after the last step ends (2029-01-01): the program's maximum
   (120) **minus those 36** = **84 payments**, at the **lowest level payment, to the cent, that pays the loan
   off** (the last payment may be smaller). If that payment is under the program minimum, the minimum is used with
   as many payments as it takes.
4. Runs the payoff check on the whole schedule. If the steps alone already pay the loan off, there is no rest term.
5. Saves every term in **one transaction**, and the loan's due date and current term as for any saved term. The
   disclosure figures describe the whole schedule, and **one repayment disclosure** goes out (a pending term on
   the loan is enough; the nightly run makes one per loan).

Rules:

- A step is a payment (more than $0, 2 decimals), a number of payments (1 or more) and a first due date (day 1–28).
  **A reduced step may be below the program's minimum payment, but only for staff granted Payment Term › Is
  Reduced Payment** (Users page; decided by the users, Q-147). Without it, every step must be at least the minimum.
  **Every step must pay at least one month of interest**: the principal today × the annual rate ÷ 12, rounded up to
  the cent. Each step's effective date is today, or its first due date if that's earlier. The rest keeps the due day
  of the last step. The whole plan is in the audit history.
- The usual schedule rules still apply: no more than 2 months between steps, the next due date moves to the
  schedule if needed, and a loan in a billing group with other loans keeps the group's due day.
- If the program's maximum is already used up by the steps (36 of 36), there is no rest term, and the steps must
  pay the loan off on their own, or the plan is refused with what would.
- **Check** shows the worked-out rest and the payoff check without saving.
- Nothing about a **deferment** is built yet. A deferment (Q-131) is meant to **keep the payments already counted**
  toward the maximum: a loan that made 18 payments and then went into deferment returns to repayment with the
  maximum minus 18. Whether skipped months count: Q-147 (a).

### Deferred loans (R-76, 2026-11-16)

Some loan programs **load in a deferred status**: the borrower doesn't repay yet. Decided 2026-11-16:

- **The choice is on the loan program** (set on the Loan Programs page). ✅ (2026-11-18) Not a yes/no any more: the program names **one deferment type to load into** (`LoadsIntoDefermentTypeCode`, empty = straight into repayment). See "Deferment types per loan program" below. Wherever this section says `LoadsDeferred`, read "the program loads into a type".
- A loan from such a program loads with `LoanStatus` = `DEFERRED`. It has **no payment term** (so no
  `CurrentPaymentTermId`, and no first payment due date), **no `NextPaymentDueDate` or `PaymentDueDay`**, and
  **no repayment disclosure** is made or queued (the nightly disclosure job skips it).
- **Payments are not required.** With nothing due, `DaysPastDue` and `AmountPastDue` stay 0, so no late
  schedule step fires and no late fee is charged. No bill is made (bills are for `ACTIVE` loans).
- **Interest accrues.** The nightly interest job must treat `DEFERRED` like `ACTIVE`. Interest is charged day
  by day exactly as for any loan (simple daily, actual/actual, Q-29).
- A **repayment trigger date** (`RepaymentTriggerDate`, R-77) says when the repayment terms should be
  **generated**. On that date the loan stops being deferred, gets its terms, and its repayment disclosure is made
  like any new loan's (Q-89). **How the date is set, who or what generates the terms, and what happens to the
  interest accrued meanwhile are not decided: Q-131.** Nothing is built for the trigger until Q-131 is answered.

Not yet decided (Q-131 – Q-133): whether payments are **accepted** during deferment, billing groups and
credit reporting for a deferred loan, and changing or cancelling a trigger date.

**Pending terms (users, 2026-11-17; Q-131 g, h).** A number of days before the trigger date, or before a
deferment ends, the repayment terms are created as **pending** and the repayment disclosure is sent. Payment
terms then have three states: **pending** (created, not in force, never billed), **current** and **historical**
(replaced or suspended, R-82). Proposed: a `PaymentTerm.State` replaces today's *Current / Replaced / neither*
reading; the nightly job turns a pending term current on the trigger date.

✅ **Decided 2026-11-18 (business, Q-131):**
- **The number of days is on the deferment type** (`DefermentType.PendingTermsDaysBefore`), not on the program (this replaces the earlier `LoanProgram.PendingTermsDaysBefore` proposal). The number itself is still to be set per type (ask Compliance).
- **The date.** The loan arrives with an optional repayment date. If a loan loads deferred without one, the date is the load date plus the program's **default deferred length** (`LoanProgram.DefaultDefermentLength`, a number of months; months or days is to confirm).
- **The terms** are made by the nightly batch, with no staff approval, using the same formula as a loan that loads into repayment (program maximum payments and minimum payment, Q-88).
- **The maximum counts the loan's whole life:** payments scheduled or made so far are taken off the program maximum (120 − 12 = 108), as in reduced-payment plans (Q-147). Deferred months don't count.
- **Default length** is in **months** (`LoanProgram.DefaultDefermentLength`).
- **Dates.** A deferment always has an end date (staff must enter one when they put a loan into deferment, R-80). Repayment starts the **day after** it ends; the **first payment date is worked out exactly as for a loan that arrives in repayment**: the repayment start date plus the program's `DaysToFirstPayment`, then the due-day rules (1–28). ✅ (users, 2026-11-18) Consistency wins over the earlier "one month" example.
- **Notice.** ✅ The letter a month before the deferment ends **is the repayment disclosure**, sent with an **email** (the type's days-before setting says how long before).
- **Staff may edit pending terms** before they start, and ✅ **any change to terms sends a new disclosure** (Q-89).
- **How the batch picks the terms.** Start with the remaining payments (program maximum − payments counted). If the payment that pays the balance off in that many payments is **below the program minimum**, try **fewer payments** until it is at or above the minimum; the payment is then the amount that pays the loan off in that number of payments (never below the minimum). The search **stops after 500 tries** (users, 2026-11-18). If it stops without an answer: the terms use the **minimum payment and the nearest whole number of payments that fits**, **no repayment disclosure is made**, and the loan goes on a **report of pending terms to review** so staff can change the terms by hand and ask for a disclosure.
- **Payments on a deferred loan are accepted** (Q-132 a, 2026-11-18). They apply late fees → interest → principal like any payment and **do not end the deferment**: the loan stays `DEFERRED`, with no due date. The deferred months are not skipped payments, so nothing counts toward the program's maximum number of payments (they are not scheduled payments).
- **A deferred loan is not billed** and is left out of billing groups until repayment starts (Q-132 b). Billing deferred loans may come later (group numbers 75–99 are held back).
- **Credit reporting** follows the HELMS credit cycle (`SLBCR21P`, activity `08`): see Q-132 (c). Built in Phase 8.
- **ACH and forgiveness** are allowed on a deferred loan (Q-132 d). `DEFERRED` is on the status list (Q-26, Q-77).
- **Staff can move or end a deferment early**, with a reason required, and it needs `LoanDeferment › End Date` = U (Q-133). The audit history records who and why.
**Built 2026-11-18 (slice 2a):** the nightly deferment job (`DefermentRunner`, `Sls.Jobs.Deferment`, 00:50) makes the pending terms the type's days before the end, with the search in `RepaymentTermSearch` (bisection over the number of payments, never more than 500 tries); marks them for the repayment disclosure (the letter run makes it for a deferred loan too, from the terms and what is owed projected to the start of repayment); and the day after the deferment ends makes the loan `ACTIVE` with its due date, ends the deferment, and puts the loan in its billing group. If the search can't settle (or a loan's terms were never reviewed) the term is made with no disclosure status and the loan stays `DEFERRED`; the **Deferred Loans report** lists it as *Terms need review*. Staff edit a deferred loan's pending terms on the Payment Terms page; saving one queues a new disclosure. A *needs review* loan staying deferred past its start date is my reading of "staff review first" and is to confirm.

**Built 2026-11-18 (slice 2b):** `DefermentService` and the **Deferment** tab on the Loans page.
- **Putting a loan in repayment into deferment** (R-80, Q-135): an `ACTIVE` loan with at least one payment already due, a type its program allows (a type that needs special permission also needs `Loan Deferment › Is Restricted Type` = U), and a last day of today or later. The loan becomes `DEFERRED` (due date, due day and current term emptied, partial-payment counter zeroed, `RepaymentTriggerDate` = last day + 1) and a `LoanDeferment` opens, starting today. The loan's terms are **kept as history, with their payment counts cut back to the payments that came due before the deferment**, so the deferred months are not scheduled payments (this is how "suspended" is done, with no new status). **A payment that came due and was missed still counts** toward the program's maximum (Q-135).
  - **A loan that is past due** (`DaysPastDue` or `AmountPastDue` above 0) can be deferred for any type, but only with `Loan Deferment › Is Granted While Past Due` = U (recorded on the deferment). The loan comes out of the deferment **not behind**: `DaysPastDue`, `AmountPastDue` and `DateOfFirstDelinquency` are cleared when it is deferred, so the delinquency clock starts fresh with the new due date. Late fees already charged **stay owed** unless the person ticks **Waive the late fees already charged**, which waives all of them (needs Add new records on `Loan Late Fee Waiver`, Q-34) and records the amount in `LoanDeferment.LateFeesWaived`; the waivers and journal rows are written in the same transaction.
  - **Back-dating:** a **first day** before today needs `Loan Deferment › Is Back Dated` = U. It can't be before the loan's open date or the day after a previous deferment's last day, and can't be in the future. Only payments due **before** the first day count toward the maximum; payments the borrower made later stay applied.
  - **Bills and ACH debits:** every bill for a due date on or after the first day, and not already replaced or cancelled, is marked `CANCELLED` (with the reason in `HeldReason`, and the rows' due date cleared so the loan can be billed for that date again later). A bill that also carries other loans is left and reported to the person, who asks billing staff to re-make it. The borrower's **ACH stays on file** and is simply not debited: a deferred loan is not billed (Q-132), so nothing is queued. Staff can still remove ACH by hand.
  - **Partial payments:** the counter is $0.00 when the loan is deferred and again when repayment starts (the nightly run sets it).
  - Undoing a deferment granted on a past-due loan is refused, because its old due date has passed (Move or end it instead).
- **Pending terms** are the terms first due on or after the deferment began; older terms are history (`PendingTerms`). When repayment resumes the program's maximum payments less the history's payments is what the search may use (120 − 2 = 118), and the schedule's gap over the deferment is not a problem (`TermPlan.Deferments`).
- **Moving or ending a deferment** (Q-133): the new last day with a reason, `Loan Deferment › Expected End Date` = U. Pending terms made for the old date are **deleted** (needs `Payment Term › Delete records`) and the nightly run makes them again, with a new disclosure. The reason is added to the deferment's note.
- **Repayment notice email** (Q-131): `LoanProgram.RepaymentNoticeEmailTemplateCode` (an email template, set on Loan Programs). The deferment run emails the borrower when it makes the pending terms with a disclosure queued; the merge fields are the late-notice ones, with `NextPaymentDueDate` and `ScheduledPayment` from the pending term. No template, no address or a failed send never stops the terms being made, and the email isn't sent again if staff later edit the terms.
- `LoanDeferment.Note` is now 2,000 characters (moves are appended). Migration `DefermentNotice` (Dev only).

- **Undoing a deferment** (the "oops I messed up" button, users 2026-11-18): `DefermentService.CancelAsync`, `Loan Deferment › Status` = U. Allowed only while the deferment is open and only for a loan that was in repayment (granting one saves what it looked like: `PriorNextPaymentDueDate`, `PriorPartialPaymentAmount`, `PriorCurrentPaymentTermId`, `PriorTermCounts`). It puts the loan back as it was: `ACTIVE`, the old due date and current term, the terms' payment counts, `RepaymentTriggerDate` cleared; pending terms made meanwhile are deleted (`Payment Term › Delete records`). The deferment is kept, `CANCELLED`, with the reason in its note. Refused if the due date it would go back to has already passed (the loan would be late), and for a loan loaded deferred (move or end it instead). Migration `DefermentUndo` (Dev only).

**Not built yet:** credit reporting (Phase 8, Q-132 c).

### Deferments after repayment has begun, and deferment types (R-80 – R-82, 2026-11-17)

✅ **Decided 2026-11-17:** a loan **already in repayment** (`ACTIVE`) can also be put into deferment, not only
loaded deferred. There are **several kinds of deferment** (for example in-school and forbearance, and probably
more: the list is Q-134). While deferred, **interest keeps accruing** (the nightly job treats `DEFERRED` like
`ACTIVE`) and nothing is due.

**DefermentType** (a control table, like payment codes, kept by administrators)

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `DefermentTypeCode` | varchar(10) PK | ✔ | ✅ Starting list (2026-11-18): `INSCHOOL`, `FORBEAR`, `MILITARY`, `MEDICAL`, `UNEMPLOY`; administrators can add more. Can't be changed once added |
| `Description` | nvarchar(100) | ✔ | |
| `IsActive` | bit | ✔ | Off = can't be chosen for new deferments; old ones keep it |
| `RequiresSpecialPermission` | bit | ✔ | ⚠ (proposed 2026-11-18, to confirm) On for a type like forbearance: granting it takes the permission `LoanDeferment › Grants Restricted Type` = U (same pattern as `Payment Term › Is Reduced Payment`), so a site can give it to managers only. Default 0 |

✅ (users, 2026-11-18) **Every type accrues interest, and that interest is owed**: there is no accrues-interest setting (the old `AccruesInterest` column is dropped). **No type has a maximum length**: a cap would only be overridden, so the control is the permission above, not a limit. Every deferment is logged (who, when, type, dates, note).

**Deferment types per loan program** ✅ (users, 2026-11-18)

- **`LoanProgramDefermentType`** (program + type, both required, unique together): the types a program **allows**. Staff can only put a loan into a type its program allows (R-80). A program may allow none, one or several.
- **`LoanProgram.LoadsIntoDefermentTypeCode`** (nullable FK to `DefermentType`): the **one** type a loan of this program is loaded into, or empty to load straight into repayment. It must be one of the program's allowed types. It replaces `LoadsDeferred` (never built). Applies to new loans only.
- A **type carries its own rules** (columns on `DefermentType`; the list is Q-134), for example whether interest accrues and a maximum length.

**Interest during a deferment is never capitalized** ✅ (users, 2026-11-18). Interest accrued while deferred stays in the loan's **unpaid interest**; it is **never added to principal**, at the end of any type of deferment. Reason: capitalizing makes IRS 1098-E reporting complicated. So **no separate bucket is needed**: unpaid interest is already its own balance, payments pay it before principal, and the amount accrued in a period can be read from the daily interest records between the deferment's dates. Nothing is added to the loan for this. If capitalization is ever wanted, that is a new decision with its own spec (the per-period total would then need to be stored).

**LoanDeferment** (one row for each period a loan is deferred; never deleted)

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanDefermentId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `DefermentTypeCode` | varchar(10) FK | ✔ | |
| `StartDate` | date | ✔ | The day the deferment starts. A loan loaded deferred (R-76) starts on its interest start date |
| `ExpectedEndDate` | date | ✔ | ✅ (2026-11-18) The day the deferment is to end; **repayment starts the next day** (the loan's repayment trigger date, R-77, is `ExpectedEndDate` + 1). Always set |
| `EndDate` | date | | The day it actually ended (empty while open) |
| `SuspendedPaymentTermId` | int FK | | The payment term in force when a loan **in repayment** was deferred (empty for a loan loaded deferred). The term is kept, not deleted or moved |
| `Status` | varchar(10) | ✔ | `OPEN`, `ENDED`, `CANCELLED` (entered by mistake: kept, with a reason in `Note`) |
| `IsGrantedWhilePastDue` | bit | ✔ | ✅ (2026-11-19, Q-135) The loan was behind when granted. Granting such a deferment takes `Is Granted While Past Due` = U. Default 0 |
| `IsBackDated` | bit | ✔ | ✅ (2026-11-19, Q-135) `StartDate` is before the day it was granted. Takes `Is Back Dated` = U. Default 0 |
| `LateFeesWaived` | decimal(19,2) | ✔ | ✅ (2026-11-19, Q-135) Late fees waived at grant because the person asked. Default 0 |
| `Note` | nvarchar(500) | | Why, in the staff's words |

At most one `OPEN` deferment per loan (a filtered unique index, so use `sqlcmd -I`). `Loan.RepaymentTriggerDate`
(R-77) is the open deferment's `ExpectedEndDate`, kept on the loan so jobs can find it quickly.

**What happens to the repayment record when a loan in repayment is deferred (answered: Q-135).**
The payment terms are **kept where they are, not archived to another table**: terms are never deleted (a
replaced term already stays on the loan, shown as *Replaced*, section "Payment schedule and payoff check"), and
moving rows out would break the reports, disclosures and audit history that read them. Instead:
1. The term in force gets the status **Suspended** (shown beside *Replaced*) and is linked from the deferment.
   `CurrentPaymentTermId`, `NextPaymentDueDate` and `PaymentDueDay` are emptied, like a loan loaded deferred.
2. Nothing falls due, no bill is made, no late step fires, and no repayment disclosure is sent.
3. When the deferment ends, **new terms are generated** (Q-131) as a new term with its own repayment disclosure.
   The suspended term stays as history. The "no more than 2 months between steps" rule (Q-88) does **not** count
   the deferred months as a gap.
Answered 2026-11-19 (Q-135): a loan that is **past due** can be deferred with its own permission and comes out not behind; late fees stay owed unless the person waives them; a **partial payment** counter restarts at $0.00; queued bills are cancelled and the borrower's ACH is paused (see "Putting a loan in repayment into deferment" above). The 2-month rule (Q-88) applies only to terms within repayment: it lets staff change a term, for example the due day, without a long hole, and a gap that holds a deferment is not checked by it.

### LoanEvent: the loan's timeline (R-83 – R-85, 2026-11-17)

✅ **Decided 2026-11-17:** a loan's page shows a **timeline of milestone events** over its whole life: *what
happened to the loan*, as opposed to the **change history** (the AuditLog: *who changed which field and when*) and
the **transaction journal** (balance changes). One row for each milestone, written by the service that did the
thing, **in the same database transaction**, so a milestone can't be missing or invented. **Never edited or
deleted**; a correction is a new event (like notes, Q-66).

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanEventId` | bigint identity PK | ✔ | Increases in the order written |
| `LoanId` | int FK | ✔ | |
| `EventDate` | date | ✔ | The business day it took effect (a backdated change keeps its own date; when it was written is the standard `CreatedAtUtc`, and who, the standard stamp) |
| `EventType` | varchar(20) | ✔ | See the list below |
| `Summary` | nvarchar(200) | ✔ | One line staff read, e.g. "Repayment terms generated: 10 payments of $100.00 from 2026-11-01" |
| `Details` | nvarchar(2000) | | The facts that belong with it, in plain text (see **Terms shown** below). Never an SSN, driver license or bank account number (the same masking rule as everywhere) |
| `PaymentTermId` | int | | For term events (no foreign key: see below) |
| `LoanDefermentId` | int FK | | For deferment events |

Event types (✅ all accepted, Q-136; ⚠ marks the ones not written yet):

| Type | Written when |
|------|--------------|
| `LOADED` ✅ | The loan is loaded (API or Loan Entry): its program, principal and whether it loaded deferred |
| `TERMS_GENERATED` ✅ | A payment term is generated or added. `Details` **shows the terms**: payment amount, number of payments, first and last due dates, the APR, the amount financed and the total of payments (the same figures the repayment disclosure prints) |
| `DEFERMENT_BEGAN` ✅ / `DEFERMENT_ENDED` ✅ | A deferment starts or ends, with its type and the dates |
| `ACH_BEGAN` ✅ / `ACH_ENDED` ✅ | The loan goes onto ACH (with the rate discount that came off), and later leaves it (and puts it back) |
| `RATE_CHANGED` ✅ | A **variable-rate** loan's rate changes (from the schedule), with the old and new rate. One event for each change, **not** one for each day |
| `TERMS_CHANGED` ⚠ | A new term replaces an earlier one (terms changed, due day moved) |
| `STATUS_CHANGED` ⚠ | Paid off, closed, charge-off, bankrupt, deceased, forgiven, etc. (Q-26, Q-77) |
| `FORGIVEN` ⚠ | A forgiveness is posted (R-72) |
| `FEE_CHARGED` ⚠ / `FEE_WAIVED` ⚠ | A late, returned-payment or skip-tracing fee is charged or waived (R-86 – R-88) |
| `DISCLOSURE_SENT` ⚠ | A repayment disclosure is sent |

✅ **Built 2026-11-19 (Q-136, all of it answered by the business).** Beyond the original list, the Timeline also shows `DEFERMENT_MOVED`
(an end date moved), `FIRST_DELINQUENT` and `CAUGHT_UP` (delinquency milestones). `RATE_CHANGED` (variable-rate loans) and `FORGIVEN` are in the type list but
written once those features exist (the rate schedule job, forgiveness R-72). `FEE_CHARGED` also covers a late fee waiver that was undone (the fee is owed again).
- **Who writes them:** the service that did the thing, in the same save: the loan load (`LOADED`, `TERMS_GENERATED`, a loan that loads deferred), `PaymentTermService`
  (`TERMS_GENERATED` for a loan's first terms, `TERMS_CHANGED` after), `DefermentService` and the nightly `DefermentRunner`, `LoanAch` (every route onto or off ACH:
  Loans page, billing group, account API), the payment ledger (paid in full, and no longer paid in full after a reversal), `LoanService` (a staff status change), the
  delinquency job (late fees, first delinquent, caught up), `LateFeeWaiverService`, and the disclosure run. A status change to or from `DEFERRED` is left to the deferment events.
  Code: `LoanTimeline` (adds an event to the caller's save).
- **No foreign key on `PaymentTermId`** (a pending term can be deleted and made again; its events stay). `LoanDefermentId` is a foreign key (deferments are never deleted).
- **Permissions:** a `LoanEvent` is **not in `FieldCatalog`**: whoever can see the Loans page can read the Timeline (no separate permission, Q-136 c); adding one is
  exempt from the save guard (only the services add them); changing or deleting one is refused for everyone but SYSTEM. It is `[NotAudited]`: it is itself the record.
- **Read:** `LoanTimelineService.GetAsync` (newest first, the latest 1,000). Staff only, on screen: not in the account API and no printed version (Q-136 d).
- **Loans loaded before the Timeline existed** (Q-136 b): `dotnet run --project src/Sls.Api -- --build-loan-timelines [--dry-run]` builds their earlier events once from the
  loan, its terms, deferments, late fees and waivers, disclosures and the change history (status, ACH, delinquency). Best effort: each built event's details say it was built
  later, a loan that already has any event is left alone, so running it again changes nothing. Migration `LoanTimeline` (Dev database only).

### LoanFee: fees other than late fees (R-86 – R-88, answered 2026-11-19, Q-137 – Q-139)

✅ **Built 2026-11-19** in two steps: step 1 (fee table, balances, program settings, charging a skip tracing fee, waivers) and step 2 (the payment order, the payment columns, the reversal reason and the returned payment fee, payoff and the end-of-day check). Built 2026-11-20: undoing a fee waiver, and the fee balances in the bill, the disclosure and the payment term plan (the bill's "late fees" figure is every fee owed; late notices have a separate `OtherFeesAmount`). Built 2026-11-20: the reversal reason and returned payment fee for group payments (one fee per group payment). Not built yet: the ACH return file (Phase 7b).

Beyond the late fee (R-12, per missed installment, LoanLateFee), lenders charge two more fees: a **returned payment
fee** (a bounced check, or an ACH debit the bank returned) and a **skip tracing fee**, charged for the work of finding
a borrower the lender can't reach. Each type has its **own balance** on the loan (below), apart from the late fee
balance, and is **outside the program's lifetime late fee maximum** (Q-138).

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanFeeId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `FeeTypeCode` | varchar(10) | ✔ | `RETURNED` (bounced check or returned ACH), `SKIPTRACE`. Late fees stay in LoanLateFee. Check constraint |
| `Amount` | decimal(19,2) | ✔ | The program's fixed amount, cut to its maximum (Q-137a, Q-139a). Above 0 |
| `EffectiveDate` | date | ✔ | The day it counts for |
| `PaymentId` | int FK | | `RETURNED`: the payment that was returned (reversed). **Unique** (filtered, where not empty): one returned-payment fee for each returned payment, never charged twice |
| `Reason` | nvarchar(500) | ✔ | `SKIPTRACE`: what staff found (returned mail on which address, disconnected phone, no reply). Required. `RETURNED`: the reversal reason or the ACH return code |
| `WaivedAmount` | decimal(19,2) | ✔ | The part staff have waived with a reason (Q-34). Default 0. A waived fee never becomes chargeable again |

A skip tracing fee can be charged **again** for a later effort (each with its own note). A returned-payment fee is
charged **once** per returned payment.

**Program settings** (on LoanProgram, ✅ Q-137, Q-139): `ReturnedPaymentFeeEnabled` (bit, default off), `ReturnedPaymentFeeAmount`
and `ReturnedPaymentFeeMaximum` (decimal(19,2)), `SkipTraceFeeEnabled` (bit, default off), `SkipTraceFeeAmount` and
`SkipTraceFeeMaximum`. A fee type that is switched off can't be charged for that program. The amount is cut to the
maximum when one is set; the maximum can't be below the amount.

**Loan balances** (on Loan, the same trio as the late fee): `ReturnedFeeAssessed`, `ReturnedFeePaid`, `ReturnedFeeWaived`,
`SkipTraceFeeAssessed`, `SkipTraceFeePaid`, `SkipTraceFeeWaived`, all decimal(19,2), default 0. Each balance is
assessed − paid − waived. They change only through the fee, payment and waiver services, never typed in.

**Payments**: a payment row gains `ReturnedFeeAmount` and `SkipTraceFeeAmount` (the parts applied to each balance,
default 0), so reversing it puts each balance back. The standard order is
**late fees → returned-payment fees → skip-tracing fees → interest → principal**; the `LATEFEE` application code still
sends all the money to the late fee balance only, and a new `FEES` method is **not** added (Q-91 is unchanged).

**Charging**:
- `RETURNED`: reversing a payment with the new reason **Returned** offers the fee (staff confirm); the ACH return file
  (Phase 7b) charges it automatically. A reversal records its reason (new `ReversalReason` on Payment).
- `SKIPTRACE`: staff choose **Charge skip tracing fee** on the Loan page, with a required note. The service **refuses**
  it when the borrower is under SCRA protection (Q-93, R-92) or has an identity theft claim (Q-78), or the program has it off.
- Each fee writes a journal row (`FEE`, non-cash, section LoanTransaction) and a timeline event `FEE_CHARGED`;
  a waiver writes `FEEWAIVE` and `FEE_WAIVED`, as late fee waivers do.
- **Undoing a waiver** (✅ built 2026-11-20, as for late fees, Q-151): each waiver is its own **`LoanFeeWaiver`** row (never deleted: `LoanFeeWaiverId`, `LoanFeeId`, `Amount` > 0, `Reason` (500), `WaivedDate`, `IsReversed`, `ReversedDate`, `ReversalReason`). Staff with **Loan Fee Waiver › Is Reversed** = U undo one with a reason: the fee's `WaivedAmount` and the loan's `…FeeWaived` go **down** by its amount, a `FEEWAIVE` journal row of **plus** the amount is written (non-cash) and a `FEE_CHARGED` timeline event says the fee is owed again. A waiver is undone once. The migration gives each waiver made before this (a fee with a waived amount and no waiver rows) **one row** for its whole waived amount, reason "Waived before waivers were listed one by one", dated the fee's date.
- ⚠ Compliance has not answered whether either fee is limited or forbidden in some states (Q-137e) or limited to a real
  vendor cost (Q-139c). Both stay **off by default per program** until it does.

---

## Payment

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `PaymentId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `InterestAmount` | decimal(19,2) | ✔ | ✅ Applied first |
| `LateFeeAmount` | decimal(19,2) | ✔ | ✅ The part applied to late fees (the late fee balance is paid first, then the two fee balances below, then interest, then principal) |
| `ReturnedFeeAmount` | decimal(19,2) | ✔ | ✅ (Q-138) The part applied to the returned-payment fee balance. Default 0. Reversing the payment puts it back |
| `SkipTraceFeeAmount` | decimal(19,2) | ✔ | ✅ (Q-138) The part applied to the skip tracing fee balance. Default 0 |
| `PrincipalAmount` | decimal(19,2) | ✔ | ✅ Applied last |
| `TotalAmount` | computed | | Interest + late fee + returned-payment fee + skip-tracing fee + principal |
| `EffectiveDate` | date | ✔ | Date the payment counts for interest |
| `ProcessedDate` | date | ✔ | Date the system posted it |
| `PaymentSource` | char(1) | ✔ | ✅ `A` ACH, `C` Check, `O` Other |
| `IsReversed` | bit | ✔ | ✅ Payments are reversed, never deleted (for example a returned ACH payment) |
| `ReversalReason` | varchar(10) | | ✅ (Q-137) Why it was reversed: `RETURNED` (returned for insufficient funds; offers the returned-payment fee), `ERROR` (posted wrongly), `OTHER`. Required with a reversal; a note may be added |
| `AchReturnCode` | char(3) | | ✅ (R-28) For a reversed ACH payment the bank returned: the NACHA return code, e.g. `R01`. *Built with the NACHA phase*; set by the return file load (R-112), see "ACH files: origination, returns and notifications of change" |
| `MonthsAdvanced` | int | ✔ | How many months this payment moved `NextPaymentDueDate` forward (0, 1, 2…) |
| `DueDateBefore` | date | ✔ | `NextPaymentDueDate` before the payment. A reversal moves the date back to this |
| `DueDateAfter` | date | ✔ | `NextPaymentDueDate` after the payment |
| `PartialBefore` | decimal(19,2) | ✔ | Loan's `PartialPaymentAmount` before the payment. A reversal puts it back |
| `PartialAfter` | decimal(19,2) | ✔ | Loan's `PartialPaymentAmount` after the payment |
| `ApplicationCode` | varchar(10) FK | | ✅ (Q-91) → PaymentApplicationCode. Empty = standard |
| `ApplicationMethod` | varchar(10) | ✔ | ✅ (Q-91) Copied from the code when posted: `STANDARD`, `PRINCIPAL`, `INTEREST` or `LATEFEE`. Default `STANDARD` |
| `AdvancesDueDate` | bit | ✔ | ✅ (Q-91) Copied from the code when posted. Default yes |
| `GroupPaymentId` | int FK | | ✅ (Q-96) → GroupPayment. Set when this payment is one loan's piece of a billing group payment |

The payment keeps its own copy of the method and the due date flag, so it's reapplied exactly the same way
after a backdated payment or a reversal, even if the code is changed later.

### PaymentApplicationCode ✅ (Q-91)

The codes staff choose from when posting a payment.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `ApplicationCode` | varchar(10) PK | ✔ | Letters, digits, `-` and `_`. Fixed once added |
| `Description` | nvarchar(100) | ✔ | |
| `ApplicationMethod` | varchar(10) | ✔ | `STANDARD` (late fees → interest → principal), `PRINCIPAL`, `INTEREST` or `LATEFEE` (all of the money to that one balance). Fixed once added |
| `AdvancesDueDate` | bit | ✔ | Only payments with this set move `NextPaymentDueDate` (the due date rules below). Without it, the due date and `PartialPaymentAmount` stay as they were |
| `IsForgiveness` | bit | ✔ | ✅ (R-120, built 2026-11-30) Default 0. Marks a forgiveness code: non-cash, and what the year-end 1099 processing counts. See "Forgiveness methods, the query, batches and reversal" |
| `IsActive` | bit | ✔ | Only active codes can be chosen. A code that's been used can't be deleted |

- A **single-balance payment can't be more than that balance** on its effective date (interest is the accrued
  interest rounded to cents). Posting one that is, is refused.
- The same goes when it's **reapplied**: if a backdated payment or a reversal would leave a later single-balance
  payment too big for its balance, that backdated payment or reversal is refused, naming the payment that
  wouldn't fit. Staff reverse that payment first.
- Anyone who can post payments can use any active code. Loads, and later ACH debits, post without a code.

### Posting, backdating and reversing ✅ (Q-61 – Q-64)

- A payment effective on day D first brings interest up to D − 1, then pays: late fees, returned-payment fees, skip-tracing fees (Q-138),
  then interest (rounded half up to cents), then principal. Day D's interest is charged on the new balance.
- The scheduled payment for the due date rules is the amount due on the loan's next due date (the term that
  date falls in, Q-88).
- A payment can't be more than the payoff amount (Q-63). One that clears everything marks the loan PAIDOFF (Q-64).
- **Backdated payments and reversals recalculate from that date.** The later payments and interest days are
  undone, then reapplied in date order (same-day payments in posting order) on the corrected balance. Each
  recalculated day keeps the rate it was charged at, so a later rate change never rewrites history. The
  amounts of later payments stay the same; only their split between interest, fees and principal can change.
  Every change is in the audit history.
- *Phase 7:* late fee charges must join this recalculation as dated events.
- ✅ (Q-83) Posting, reversing, accruing and loading also write **LoanTransaction** journal rows (below), so
  the cash/non-cash report can explain every balance change.

### Due date rules ✅

The whole payment is **always applied to the loan** right away (late fees → returned-payment fees → skip-tracing fees → interest → principal). These
rules only decide how far `NextPaymentDueDate` moves. No money is ever held back.

1. **Scheduled payment** = the `ExpectedPaymentAmount` of the term the due date falls in (see
   [Payment schedule](#payment-schedule-and-payoff-check-q-88)).
   **Threshold** = scheduled payment × `OnTimePaymentPercent`.
2. **Available** = this payment's **full** amount + the loan's `PartialPaymentAmount`. ✅ The full amount
   counts, including any part that went to late fees. For example, a $100 payment with $10 applied to fees
   still counts as $100.
3. **Whole months**: while *Available* covers the scheduled payment of the due date, take that amount off and
   move to the schedule's next due date. ✅ (Q-88) The next due date is the next one in the schedule, so when
   a new term starts on another day of the month the due date moves to it (Oct 1 → Nov 15 in the example
   above), and `PaymentDueDay` changes with it. After the schedule's last payment, due dates carry on monthly
   on the same day at the last term's amount.
4. **Leftover** = what's left of *Available*.
   - If the leftover is **≥ the threshold** of the next scheduled payment, advance **one more month** and set
     `PartialPaymentAmount` to 0.
   - Otherwise the leftover becomes the new `PartialPaymentAmount`.
5. The late schedule (email, call, letter, late fee) is measured from `NextPaymentDueDate`. A paid-ahead
   borrower triggers no late actions until their advanced due date passes.
6. A reversed payment puts the loan's `NextPaymentDueDate` and `PartialPaymentAmount` back to that payment's
   `DueDateBefore` and `PartialBefore`. (Reversing a payment that isn't the latest one means replaying the
   later payments. The system does this automatically.)
7. Due dates are always on day 1–28 (see `PaymentDueDay`), so moving forward a month never lands on a day
   that doesn't exist.

Worked example: scheduled $100.00, on-time 90%, so the threshold is $90.00.

| Payment | Partial before | Available | Whole months | Leftover | Months advanced | Due date | Partial after |
|---------|----------------|-----------|--------------|----------|-----------------|----------|---------------|
| *start* | | | | | | Mar 1 | $0 |
| $150.00 | $0 | $150 | 1 | $50 (< 90) | 1 | Apr 1 | $50 |
| $45.00 | $50 | $95 | 0 | $95 (≥ 90) | 1 | May 1 | $0 |
| $50.00 | $0 | $50 | 0 | $50 (< 90) | 0 | May 1 | $50 |
| $50.00 | $50 | $100 | 1 | $0 | 1 | Jun 1 | $0 |
| $190.00 | $0 | $190 | 1 | $90 (≥ 90) | 2 | Aug 1 | $0 |
| $300.00 | $0 | $300 | 3 | $0 | 3 | Nov 1 | $0 |

---

## BillingGroup ✅ (Q-96)

Loans billed together, so a borrower with several loans pays once (one ACH debit, or one check) and the
money is split across the loans. **Every active loan is in a group** (Q-106): a borrower's first loan goes in
group 50, and the group is what lets a payment be applied to the right loans in the right amounts. A borrower
with four loans can have two in each of two groups.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `BillingGroupId` | int identity PK | ✔ | The internal key, used in page links. Staff see the **group number** below |
| `GroupNumber` | tinyint | ✔ | ✅ (Q-106) The borrower's own number for the group, **unique for the borrower**. **50–74 for repayment** groups; **75–99 are held back** for a deferred status that is billed, if one is ever added. Printed on the bill's return stub after the account number and role (e.g. `0000012345-B-50`), so a returned payment can be matched to its group |
| `PersonId` | int FK | ✔ | The borrower. Every loan in the group has this person as its borrower (`LoanParty.Role = B`) |
| `LenderId` | int FK | ✔ | Every loan in the group belongs to this lender. One lender, because each lender has its own ACH file |
| `PaymentDueDay` | tinyint | ✔ | 1–28. Every loan in the group has this due day |
| `PaymentMethod` | char(1) | ✔ | `A` ACH, `P` Paper bill |
| `AchRoutingNumber` | char(9) | | Required when `PaymentMethod = A` |
| `AchAccountNumber` | varbinary (encrypted) | | Required when `PaymentMethod = A`. Masked like every bank account number |
| `AchAccountType` | char(1) | ✔ | ✅ (2026-11-20) `C` checking (default) or `S` savings, as on the loan. Joining a group needs the same type as the group's 
| `AchPrenoteDate` | date | | ✅ (2026-11-23) The effective date of the $0 prenote sent for the group's current bank details; empty = not tested yet. Set only by the nightly ACH job; cleared when the bank details change or the group leaves ACH. See "Prenotes" under ACH files (R-26, Q-167) |
| `Description` | nvarchar(100) | | Optional note for staff |

### Joining and leaving a group

- ✅ (Q-106) **Automatic.** When a loan is loaded, it joins the borrower's lowest-numbered group (from 50) that
  it **fits**: the same lender, due day and ACH pull day (and bill day, and room: the rules below), **and the
  same payment method**. If none fits, it starts a **new group with the next free number** (51, 52…). A borrower
  can have 25 groups (50–74). A new loan is on paper, so it never joins a group that's on ACH by itself:
  joining would put it on ACH, so staff do that on purpose by moving it (below). The nightly billing job also
  assigns any active loan that has no group, so none is missed.
- **Moving.** Staff can move a loan to another of the borrower's groups it fits (**Add loan** on the Billing
  Groups page), or to a **new group of its own** (**Move to a new group**). A group left with no loans and no
  history is removed, freeing its number.
- **To join**, a loan must be `ACTIVE`, have the group's borrower and lender, and
  have the group's due day (`PaymentDueDay`). A loan on another day has its terms changed first (Payment
  Terms page, through the payoff check), then joins. A loan alone in its group can change its own due day:
  the group's day changes with it.
- The loans' programs must also have the same ACH pull day (`AchDebitDaysBeforeDue`), so the whole group is
  debited on one date, and the same bill day (`BillDaysBeforeDue`), so the group gets one bill.
- ✅ (Q-98) A group holds **at most 16 loans**: two bill pages of 8 (see [Bill template fields](#bill-template-fields)).
- While a loan is in a group **with other active loans**, terms that would change its due day are refused. Staff
  move it to a new group of its own first.
- **Payment method and bank account.** While a loan is in a group with other active loans, its `PaymentMethod`,
  `AchRoutingNumber` and `AchAccountNumber` are copied from the group, and the system keeps them in step; they
  can't be edited on the loan (change the group's). When the group's method changes, each loan gains or loses
  its ACH rate discount exactly as a loan on its own does (Q-13). A loan joining a group that's on ACH is signed
  up for ACH; one leaving keeps the method and bank account it had. A loan **alone** in its group is changed
  on the Loans page (or by the API) as before, and the group follows it.
- **A new group** takes the borrower, lender, due day, payment method and bank details of the loan it's made
  for, so nothing about the loan changes. Its borrower and lender are then fixed.
- **Leaving.** A loan that's paid off or closed stays listed in its group
  but is no longer billed or paid with it, and doesn't count toward the 16. If the payoff is reversed, it's back
  in the group's bills and payments by itself. A group with no active loans stays on file (its payments point to
  it) but can't receive payments.

### GroupPayment ✅ (Q-96)

One payment made to a billing group: the single amount the borrower paid. Each loan's piece is an ordinary
`Payment` row pointing back to it.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `GroupPaymentId` | int identity PK | ✔ | |
| `BillingGroupId` | int FK | ✔ | |
| `TotalAmount` | decimal(19,2) | ✔ | What the borrower paid. Always equals the total of its pieces |
| `EffectiveDate` | date | ✔ | Copied to every piece |
| `ProcessedDate` | date | ✔ | |
| `PaymentSource` | char(1) | ✔ | `A` ACH, `C` Check, `O` Other. Copied to every piece |
| `ApplicationCode` | varchar(10) FK | | → PaymentApplicationCode. Copied to every piece. Empty = standard |
| `IsReversed` | bit | ✔ | Reversing the group payment reverses every piece |
| `AchReturnCode` | char(3) | | For a returned ACH debit, as on Payment |

### How a group payment is split

1. **The loans:** the group's loans that are `ACTIVE` on the effective date.
2. ✅ (Q-106) **Each loan's weight** is the **total due on its line of the group's latest bill** made on or
   before the effective date (past due + current due + late fees; bills that were replaced don't count). A
   loan that isn't on that bill, and every loan when the group has no bill yet or the bill's lines are all
   $0.00, uses its **scheduled payment** instead: the same figure the due date rules use, the amount due on
   the loan's next due date (the term that date falls in).
3. **Each share** = payment × (loan's weight ÷ total of the loans' weights), rounded
   **down** to the cent. The cents left over go to the loan with the **largest weight** (a tie goes
   to the loan opened first, then the lowest loan number).
4. **A share bigger than the loan can take** (its payoff on the effective date, or for a single-balance
   payment code, that balance) is cut to that amount, and the rest is split over the other loans by step 3,
   repeated until it all fits. A payment bigger than the **whole group's payoff** is refused, as for one loan
   (Q-63).
5. **Each piece is posted** as a normal payment on its loan: late fees → interest → principal (or as its code
   says), its own due date rules, its own journal rows. Each loan's due date moves only by its own piece.
6. **Reversing** reverses the group payment and every piece together. A piece can't be reversed on its own.
   An ACH return reverses the whole group payment with its return code. ✅ (2026-11-20, as for one payment, Q-137)
   Staff **choose a reason** (Returned, Error or Other; none = Other), saved on **every piece's** `ReversalReason`.
   With **Returned** they may also **charge the returned payment fee: one fee for the whole group payment**, because the
   borrower made one payment. It is charged to **the loan with the biggest piece** (a tie goes to the loan opened first,
   then the lowest loan number), at **that loan's program amount**, and is tied to that piece (`LoanFee.PaymentId`).
   It needs **Loan Fee › Add new records**, is refused when that program doesn't charge the fee, and is saved in the same
   save as the reversal.
7. **Backdating and reapplying** keep each piece's amount: the split isn't worked out again, just as later
   payments keep their amounts on a single loan.
8. A loan that's behind gets a **bigger** share, because its bill is bigger (Q-106; before it was only its
   scheduled payment's share). Staff see the split before posting and can still post to one loan on its own.

Example: Loan A is billed $100.00 and Loan B $50.00 (neither is behind), so the bill's total is $150.00.

| Payment | Loan A (2/3) | Loan B (1/3) | Notes |
|---------|--------------|--------------|-------|
| $150.00 | $100.00 | $50.00 | |
| $90.00 | $60.00 | $30.00 | |
| $100.00 | $66.67 | $33.33 | $66.66 + $33.33 = $99.99; the leftover cent goes to A, the larger bill |
| $150.00, B's payoff is $20.00 | $130.00 | $20.00 | B's $50.00 share is cut to its payoff; the $30.00 left goes to A. B becomes PAIDOFF and leaves the group |

If A is also $200.00 past due, it's billed $300.00 against B's $50.00, so A gets 300 ÷ 350 of a payment
(a $350.00 payment is $300.00 and $50.00).

---

## BillingStatement ✅ (Q-97)

One monthly bill: a billing group's loans, or one loan on its own, for one due date. Never changed once made;
a correction is a new bill (below).

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `BillingStatementId` | int identity PK | ✔ | |
| `PersonId` | int FK | ✔ | The borrower it's addressed to (role `B`) |
| `LenderId` | int FK | ✔ | |
| `BillingGroupId` | int FK | | Set when it's a group's bill |
| `DueDate` | date | ✔ | The due date it bills for (*Date Due*) |
| `BilledDate` | date | ✔ | The business date it was made (*Date Billed*) |
| `PeriodStartDate` | date | ✔ | The day after the previous bill's `BilledDate` for any of these loans (the first bill: the earliest loan open date; no payments are on file before a loan is loaded). The payment summary covers this date through `BilledDate` |
| `BillType` | char(1) | ✔ | `A` automatic debit (ACH), `P` paper bill: the payment method on the billed date |
| `AmountPastDue` | decimal(19,2) | ✔ | Totals of the loans' rows below |
| `CurrentDue` | decimal(19,2) | ✔ | |
| `LateFeesDue` | decimal(19,2) | ✔ | |
| `TotalDue` | decimal(19,2) | ✔ | `AmountPastDue + CurrentDue + LateFeesDue` |
| `PaymentsReceived` | decimal(19,2) | ✔ | Payment summary for the period: the total of payments posted |
| `PrincipalPaid`, `InterestPaid`, `FeesPaid` | decimal(19,2) | ✔ | How those payments were split |
| `LastPaymentDate` | date | | The latest effective date among those payments. Empty if none |
| `AchDebitDate` | date | | `A` only: when the debit will be taken (due date − the program's ACH pull days) |
| `PersonAddressId` | int FK | | The address it was mailed to. Empty if the borrower has no usable address |
| `BillMessageId` | int FK | | The message printed, if any |
| `TemplateCode`, `TemplateVersion` | | ✔ | The bill template used |
| `PdfContent` | varbinary(max) | ✔ | The filled, flattened PDF, exactly as mailed |
| `PrintStatus` | varchar(10) | ✔ | `READY` (in the print folder), `PRINTED`, `MAILED`, `HELD` (not put in the folder, see below), `REPLACED` (re-made) or `CANCELLED` (the loan was deferred for that due date, Q-135; kept for the record) |
| `HeldReason` | nvarchar(200) | | Why it's `HELD`: no address, returned mail, or the print folder couldn't be written |
| `ReplacesBillingStatementId` | int FK | | Set on a bill re-made by staff; the old one is marked `REPLACED` |

### BillingStatementLoan

One row per loan on a bill, in the order printed. Unique on (`LoanId`, `DueDate`), so a loan is never
billed twice for one due date (a re-made bill takes the place of the old one's rows).

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `BillingStatementLoanId` | int identity PK | ✔ | |
| `BillingStatementId` | int FK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `DueDate` | date | | Copied from the bill, for the unique rule. Emptied when the bill is replaced, so the re-made bill's row takes its place |
| `Sequence` | tinyint | ✔ | 1–16, the order printed: loan open date, then loan number. 1–8 go on the first bill page, 9–16 on the second |
| `Installment` | decimal(19,2) | ✔ | The scheduled payment for the due date (the term it falls in) |
| `AmountPastDue`, `CurrentDue`, `LateFeesDue`, `TotalDue` | decimal(19,2) | ✔ | This loan's figures (below) |
| `InterestRate` | decimal(9,6) | ✔ | `CurrentInterestRate` on the billed date |
| `PrincipalBalance`, `InterestAccrued` | decimal(19,2) | ✔ | On the billed date (interest rounded half up to cents) |
| `PrincipalPaid`, `InterestPaid`, `FeesPaid`, `PaymentsReceived` | decimal(19,2) | ✔ | This loan's share of the payment summary |
| `NextPaymentDueDate` | date | ✔ | The loan's next due date on the billed date |

### BillMessage

Messages printed in the bill's *Account Messages* box.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `BillMessageId` | int identity PK | ✔ | |
| `LenderId` | int FK | ✔ | |
| `LoanTypeCode` | varchar(10) FK | | Empty = all the lender's programs |
| `Title` | nvarchar(100) | ✔ | |
| `Body` | nvarchar(1000) | ✔ | Plain text |
| `StartDate` | date | ✔ | Printed on bills made from this date… |
| `EndDate` | date | | …through this date. Empty = until changed |

The bill has room for one message. When several cover a bill's date, the one for the bill's program wins over
a lender-wide one, then the newest start date. A group's loans can be on different programs: a program
message is used only if it covers every loan on the bill.

### The billing run

A nightly job (`Sls.Jobs.Billing`, at 01:00 on helmsdev02, after the interest run), for **today** in the business
time zone (`BilledDate`):

1. **Which due date.** For each `ACTIVE` loan, the bill's due date is the loan's first schedule date (the
   payment schedule, Q-88) after the billed date. Its bill is due to be made on `DueDate − BillDaysBeforeDue`.
   A loan in a group is billed with its group; its group's loans share the due day and bill day.
2. **Catch-up.** A bill is made for every due date whose bill day has come and that has no bill yet, as long
   as the due date hasn't passed. So a missed night is caught up, and a loan loaded late in the month gets its
   first bill the next night. Running the job twice makes nothing new.
3. **Each loan's figures** on the billed date (*S* = the installment for the due date):
   - Behind (`NextPaymentDueDate` before the due date): past due = the scheduled payments of every due date
     from `NextPaymentDueDate` up to the bill's due date, less `PartialPaymentAmount`, current = *S*. (Worked out
     from the schedule, the same rule as `AmountPastDue`, so it doesn't wait for the nightly delinquency job.)
   - Due on that date (`NextPaymentDueDate` = the due date): past due = 0, current = *S* −
     `PartialPaymentAmount`, never below 0.
   - Paid ahead (`NextPaymentDueDate` after the due date): past due = 0, current = 0. ✅ Still billed.
   - Late fees due = `LateFeeAssessed − LateFeePaid − LateFeeWaived` (waivers come with Phase 7).
   - Total due = past due + current + late fees due (✅ Q-97).
4. **Payment summary** = the bill's loans' payments **processed** from `PeriodStartDate` through `BilledDate`,
   leaving out reversed ones.
5. **ACH bills** show the debit instead of asking for a check: *"Your payment of $X will be debited from your
   account ending 1234 on <date>. Please do not send a payment."* Only the last 4 digits are printed. The
   coupon's payment amount says `AUTOMATIC DEBIT`. *$X is the bill's total due. ⚠ The ACH file builder (Phase 7b)
   must debit the same amount; whether a debit includes past-due amounts and late fees is part of Q-75 / Q-76.*
   A bill with nothing due says instead: *"No payment is due this month. Your next payment of $X is due <date>."*
6. **Address.** The borrower's primary address. ✅ (Q-98) If it's marked returned mail, or there isn't one,
   the bill is still made and kept but `HELD` (not put in the print folder) and a staff call is queued, as for
   letters (Q-33). *Until the call queue is built (Phase 7), held bills are the work list: the Billing
   Statements page, print status `HELD`.*
7. Each bill is filled from the lender's bill template, flattened, saved, and written to the print folder
   (Q-48, setting `Billing:PrintFolder`) as `<billed date>_<lender code>_<account number>_<bill id>.pdf`. If the
   folder can't be written, the bill is `HELD` with the reason. With no folder set (development), bills are kept
   in the database only.
8. **What stops a bill:** the lender has no bill template or payment address, the template is inactive, or a
   bill of 9–16 loans uses a template without the page-number fields. The job lists each one and makes the bill
   on a later night once it's fixed (if its due date hasn't passed).

**Re-making a bill.** Staff can re-make one bill (for example after a returned address is fixed, or a
payment was posted to the wrong loan): it's worked out again as of today, gets a new id, and the old one is
marked replaced. Old bills are never deleted. It's for the same loans and due date, and is written to the print
folder like any other.

**Filling the PDF.** Each field's value is drawn into its box (shrunk to fit a narrow box, wrapped onto several
lines for addresses and messages), then the form fields are removed, so the bill is flat and can't be edited.
US phone numbers print as (512) 555-0100.

### Bill template fields

The template is a hot-fielded PDF like a letter ([docs/samples/InstallmentBillTemplate.pdf](samples/InstallmentBillTemplate.pdf)),
saved as a CorrespondenceTemplate with channel `B` (bill). On upload, field names that aren't in this list are
rejected. Amounts print as `$1,234.56`, dates as `MM/DD/YYYY`, rates as `5.125%`. Rows for loans the bill
doesn't have are left blank.

**Pages** ✅ (Q-98). The template has two pages: the **bill page** (summary, 8 loan rows, coupon) and the
**information page** (messages and contact details).
- Up to 8 loans: the bill page, then the information page: *page 1 of 2, 2 of 2*.
- 9 to 16 loans: the bill page filled twice, then the information page: *page 1 of 3* (loans 1–8),
  *2 of 3* (loans 9–16), *3 of 3*. The second bill page repeats the header and the summary. Its coupon says
  `SEE PAGE 1` and is otherwise left blank, so a borrower can't send two coupons for one payment.
- Each copy is filled and flattened on its own, then the pages are put together, so the two copies' fields
  don't clash.
- The page numbers are fields, `Bill.Statement.PageNumber` and `Bill.Statement.PageNumber.Page2`, filled
  with `PAGE 1 OF 2` and so on. ⚠ The sample template prints *PAGE 1 OF 2* as fixed text; the template needs
  those two fields before a bill with more than 8 loans can be made. A template without them still works for
  bills of up to 8 loans.

| Field | Value |
|-------|-------|
| `Bill.Statement.PageNumber`, `….Page2` | `PAGE n OF m` (above) |
| `Bill.Customer.Name`, `….Page2` | The borrower's name: first, middle initial, last, generation (Jr, Sr, II…) |
| `Bill.Account.Number`, `….Page2` | The borrower's account number and role code, e.g. `0000012345-B` |
| `Bill.Account.Number.Coupon` | ✅ (Q-106) The same with the **billing group number** after it, e.g. `0000012345-B-50`: the part sent back with the payment, so it's matched to the right group |
| `Bill.Statement.DateBilled`, `….Page2` | `BilledDate` |
| `Bill.Statement.DateDue`, `….Coupon`, `….Page2` | `DueDate` |
| `Bill.Summary.LastPaymentDate` | `LastPaymentDate` (blank if none) |
| `Bill.Summary.PrincipalPaid`, `.InterestPaid`, `.FeesPaid`, `.PaymentsReceived` | The payment summary since the previous bill |
| `Bill.Summary.BillType` | `AUTOMATIC DEBIT` or `PAPER BILL` |
| `Bill.Summary.AmountPastDue`, `.CurrentDue`, `.LateFees` | The bill's totals. **`.LateFees` is every fee the loan owes** (late fees plus returned payment and skip tracing fees, ✅ 2026-11-20), so the total due adds up and existing templates stay correct; the label printed beside it can say "Fees" |
| `Bill.Summary.PrincipalInterestDue` | `AmountPastDue + CurrentDue` |
| `Bill.Summary.TotalAmountDue` | `TotalDue` |
| `Bill.Loans.Loan1` … `Loan8` `.LoanNumber` | The loan number (*LN NBR*) |
| `….Program` | The loan program's name |
| `….Status` | The loan status, e.g. `ACTIVE` |
| `….Owner` | The lender's name |
| `….MonthlyInstallment` | `Installment` |
| `….InterestRate` | `InterestRate` |
| `….Balance` | `PrincipalBalance` |
| `….AmountPastDue`, `….TotalAmountDue` | The loan's past due and total due |
| `Bill.Payment.PaymentAmount` | Blank on a paper bill (the borrower writes it in); `AUTOMATIC DEBIT` on an ACH bill |
| `Bill.Customer.MailingAddress` | The borrower's address, one line per address line |
| `Bill.Payment.MailingAddress` | The lender's payment mailing address |
| `Bill.Messages.Title`, `.Body` | The bill message (blank if none) |
| `Bill.Servicer.Phone` | Lender `BorrowerCallCenterPhone` |
| `Bill.Servicer.Website` | Lender `Website` |
| `Bill.Payment.RoutingCode` | Lender `BillReferenceCode` |
| `Bill.Messages.AdditionalInstructions` | ACH bills: the debit sentence (step 5). Paid ahead: *"No payment is due this month. Your next payment of $X is due <date>."* Otherwise blank |


---

## RepaymentDisclosure ✅ (Q-89)

The **Loan Repayment Disclosure** (the *Loan Conversion to Repay* letter, from the staff-made template in
`docs/samples/LoanConversionToRepayTemplate.pdf`). One covers one borrower's loans with one lender. Never
changed once made, except its status.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `RepaymentDisclosureId` | int identity PK | ✔ | Printed as the *Document ID*, `RD-` and 8 digits |
| `PersonId` | int FK | ✔ | The borrower it's addressed to (role `B`) |
| `LenderId` | int FK | ✔ | |
| `BillingGroupId` | int FK | | Set when it covers a billing group |
| `Reason` | varchar(10) | ✔ | `NEW` loans, changed `TERMS`, or a staff `REQUEST` |
| `RequestedLoanId` | int FK | | `REQUEST` only: the loan staff asked on |
| `Status` | varchar(10) | ✔ | `REQUESTED` (asked for, made by the next run), `READY` (in the print folder), `PRINTED`, `MAILED`, `HELD` (not put in the folder) |
| `HeldReason` | nvarchar(200) | | Why it's `HELD`: no address, returned mail, or the print folder couldn't be written |
| `DisclosureDate` | date | | The business date it was made. Empty while `REQUESTED` |
| `PersonAddressId` | int FK | | The address it was mailed to |
| `TemplateCode`, `TemplateVersion` | | | The template used |
| `AmountPaidToBorrower` | decimal(19,2) | | The loans' principal balance (*Amount paid to you*) |
| `InitialFinanceCharges` | decimal(19,2) | | Their unpaid interest and late fees |
| `AmountFinanced` | decimal(19,2) | | The two together: everything owed (also printed as *Total loan amount*) |
| `FinanceCharge` | decimal(19,2) | | `TotalOfPayments − AmountFinanced` |
| `TotalOfPayments` | decimal(19,2) | | Every payment left, across the loans |
| `AnnualPercentageRate` | decimal(9,6) | | The APR of all the loans' payments together |
| `NumberOfPayments` | int | | Monthly payments in the combined schedule |
| `FirstPaymentDate`, `FinalPaymentDate` | date | | |
| `PdfContent` | varbinary(max) | | The filled, flattened PDF, exactly as mailed. Empty while `REQUESTED` |

### RepaymentDisclosureLoan

One row per loan, in the order printed (oldest loan first), with the loan's own figures as of the disclosure
date: `InterestRate`, `PrincipalBalance`, `InterestAndFees`, `AmountPastDue`, `TotalDue` and `PaymentDueDate`
(for the next payment due on or after the disclosure date, worked out as on a bill), and the loan's own
`AmountFinanced`, `FinanceCharge`, `TotalOfPayments` and `AnnualPercentageRate`. Unique on
(`RepaymentDisclosureId`, `LoanId`).

### The disclosure run

A nightly job (`Sls.Jobs.Letters`, at 01:30 on helmsdev02, after the interest run), for **today** in the
business time zone:

1. **What's waiting** (✅ Q-89):
   - every staff request (`REQUESTED`);
   - every active loan with a payment term whose `DisclosureStatus` is `PENDING`. Terms are marked `PENDING`
     whenever they're saved: by a loan load or Loan Entry (a **new loan**), or on the Payment Terms page
     (**changed terms**).
2. **Which loans share one** (✅ Q-89, "one per loan group"). ✅ (2026-11-17) **Loans share a disclosure only if
   their programs use the same disclosure template**; the lists below are split by template, so a borrower or
   billing group with two templates gets two disclosures:
   - A loan in a **billing group**: one disclosure for the group's active loans **that use the same template**,
     whichever loan's terms changed. A staff request on a grouped loan covers those loans too.
   - **New loans** not in a group: those for the same borrower, lender and template waiting in the same run
     (normally the same day's loads) share one, up to 16.
   - Other loans not in a group: one each.
   - A loan is "new" when it's never been on a disclosure. Every loan in a `NEW` disclosure is new.
3. **The figures.** Each loan's terms are played forward by the payoff check, as of the disclosure date (see
   [Payment schedule and payoff check](#payment-schedule-and-payoff-check-q-88)). ✅ (Q-89) For several loans,
   page 1 is **combined**: amounts are added up; the APR is worked out on all the loans' payments together
   (same method, Q-90); the interest rate prints if every loan has it, otherwise *Varies – see page 2*.
   Because it's worked out on the night, the amount financed can differ from the term's saved figures by a
   day's interest.
4. **The schedule table** (6 lines): the loans' payments are added up month by month, and months in a row with
   the same total make one line (*so many payments of $X beginning on <date>*). When a loan pays off, the amount
   steps down. More than 6 lines: the 6th covers the rest, with the range of amounts.
5. **Text written by the system:** the rate type and description (fixed; or variable, following its rate
   schedule, assuming today's rate stays; any ACH discount), the program's late fee, the payment period
   (*Monthly, due on the 1st of each month*) and loan term (months from the first payment to the last). The
   program's `DisclosureRepaymentTerms` and `DisclosureNotices` fill the two free-text boxes; several programs'
   texts are each printed once.
6. **Address and delivery** (✅ Q-89): mailed to the **borrower** only, at the primary address, written to the
   print folder (setting `Letters:PrintFolder`) as `<date>_<lender code>_<account number>_RD-<id>.pdf`. Returned
   mail or no address: kept but `HELD`, as bills are (Q-98). Email comes with Phase 7.
7. **Afterwards** the loans' `PENDING` terms are marked `SENT`, in the same transaction as the disclosure.
8. **What stops a disclosure:** the loan's program has no disclosure template or the template is inactive. The job lists each; nothing is marked `SENT`, so it's
   tried again each night.
   ✅ (Q-172, 2026-12-09) **Terms that no longer pay a loan off** (late payments or unpaid late fees have added to what's
   owed since the terms were set) **do not stop the disclosure.** Whatever would be left after the last scheduled payment, of any
   amount, is **added to the last payment** in the disclosure's figures (total of payments, finance charge, APR and the
   schedule table). The saved terms are not changed; staff can still fix them on the Payment Terms page, which makes a new
   `PENDING` term.
   ✅ (2026-12-09) **A deferred loan with no terms for repayment yet** (its only terms were saved before the
   deferment began, so they're history; see `PendingTerms`) is **not** a problem: the job lists it as `WAITING`,
   the exit code stays 0 for it, and it's tried again each night until terms for repayment are saved. Before
   this, the job played the old terms forward and reported a false "no longer pay it off".
9. More than 8 loans: both pages with loans 1–8, then page 2 again with loans 9–16.

**Staff requests** (✅ Q-68, Q-70, Q-71): on the Loans page, Payment terms tab, staff with *Repayment Disclosure ›
Add new records* ask for one. It's saved as `REQUESTED` and made by that night's run (not straight away).
A second request for the same loan or group before then is refused. A held disclosure is sent again by asking
for a new one after fixing the address.

**Itemization** (✅ Q-89): *Amount paid to you* = principal, *Initial finance charges* = unpaid interest +
late fees, *Amount financed* = both. *To confirm with Compliance along with the APR method (Q-90).*

### Repayment disclosure template fields

Page 1: `TILA.Borrower.Name` ✔, `TILA.Borrower.Id` (account number and role, e.g. `0000012345-B`),
`TILA.Borrower.Address` ✔, `TILA.Creditor.Name`, `TILA.Creditor.Address` (the lender's address, or its payment
address), `TILA.TotalLoanAmount`, `TILA.InterestRate`, `TILA.FinanceCharge` ✔, `TILA.TotalOfPayments` ✔,
`TILA.Itemization.AmountPaidToBorrower`, `TILA.Itemization.InitialFinanceCharges`, `TILA.AmountFinanced` ✔,
`TILA.Rate.Type`, `TILA.APR` ✔ (3 decimals), `TILA.Rate.Description`, `TILA.Fees.Description`,
`TILA.Repayment.Row1`–`Row6` `.NumberOfPayments` / `.AmountOfPayment` / `.BeginningOn` (Row1 ✔),
`TILA.Repayment.PaymentPeriod`, `.LoanTerm`, `.FirstPaymentDate`, `.AdditionalTerms`.

Page 2: `TILA.Borrower.Name.Page2`, `TILA.Borrower.Id.Page2`, `TILA.DisclosureDate.Page2`,
`TILA.Borrower.Address.Page2`, `TILA.Loans.Loan1`–`Loan8` `.LoanNumber` (Loan1 ✔) / `.LoanType` (program name) /
`.InterestRate` / `.Balance` (principal) / `.PastDue` / `.TotalDue`, `TILA.Loans.TotalBalance`, `.TotalPastDue`,
`.TotalAmountDue`, `.PaymentDueDate`, `.AdditionalInformation`, `TILA.Creditor.Phone`, `TILA.Creditor.Website`,
`TILA.DocumentId`. ✔ = required. Other names are refused on upload.


---

## LoanDailyInterest ✅ (Q-60)

One row per loan per day of interest: how that day's interest was worked out. Written by the nightly accrual
job, and by payment posting when it brings interest up to the payment date. Never edited by staff.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanDailyInterestId` | bigint identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `InterestDate` | date | ✔ | The day the interest is for. Unique with `LoanId`, so a day can't be charged twice |
| `PrincipalBalance` | decimal(19,2) | ✔ | The balance interest was charged on |
| `AnnualRate` | decimal(9,6) | ✔ | That day's rate: fixed, or the schedule's rate that day, minus any ACH discount |
| `DaysInYear` | smallint | ✔ | 365, or 366 in a leap year (actual/actual) |
| `InterestAmount` | decimal(19,2) | ✔ | `PrincipalBalance × AnnualRate ÷ 100 ÷ DaysInYear`, rounded to the cent, half up (Q-29) |
| `AccrualRunId` | int FK | | The nightly run that wrote it; empty when payment posting wrote it |

The loan's `InterestAccrued` and `LastAccrualDate` move with these rows. Those routine updates are **not**
written to the field-by-field AuditLog: these rows are their record, and repeating them in the audit log would
add about two rows per loan per day.

### Proposed: period interest ⚠ (Q-104, 2026-11-12, not decided)

If Compliance accepts rounding **once per period** instead of once per day (Q-104), interest is worked out by one
**period calculator** and the daily rows become an estimate that is trued up. Nothing below is built, and Q-29's
"each day is rounded to the cent" stays the rule until Q-104 is answered.

- **Calculator.** Input: a start date, an end date, the balance on the start date, and the changes inside the
  range (payments, capitalization and reversals that change the balance; rate changes from the variable schedule
  or the ACH discount). It splits the range at every change. Each period is one calculation,
  `balance × rate ÷ 100 × days ÷ days in year` (actual/actual: days in a 365-day year are divided by 365, days in
  a 366-day year by 366), rounded once to the cent, half up. The periods are added. A range that crosses a leap
  year boundary is split there too.
- **Start options (same engine).** *Normal*: the day after `LastAccrualDate`. *Inception to date*: the later of
  `LastAccrualDate` and `DateLastPaid`. *Max accrual*: `LoanOpenDate` (the day the loan came onto Pegasus).
- **At payment posting.** Before the payment is applied, interest due is recalculated through the payment's
  effective date with the calculator, and the payment goes to late fees, then interest, then principal. The
  difference from the daily rows already written is posted as an `INTADJ` journal row (a credit or a charge),
  never by deleting or changing a daily row.
- **Month end.** A Max accrual true-up for loans with no payment since the last true-up, posted as `INTADJ`, run
  before the Metro 2 snapshot (Phase 8). Payoff quotes, final payments and closing a loan always use the
  calculator, so they are exact.
- **Daily rows.** Still written by the nightly job as a convenience and audit trail (they also keep
  `InterestAccrued` current for reports). Whether to keep them, or write only period rows, is a later decision tied
  to the size of this table (about 365 rows per loan per year).

### AccrualRun

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `AccrualRunId` | int identity PK | ✔ | |
| `AsOfDate` | date | ✔ | Interest is brought up to and including this date |
| `StartedAtUtc` / `CompletedAtUtc` | datetime2 | ✔ / | `CompletedAtUtc` empty if the run stopped partway |
| `LoanCount`, `FailedCount` | int | ✔ | |
| `TotalInterest` | decimal(19,2) | ✔ | |

---

## LoanTransaction ✅ (Q-83)

The transaction journal: one row for every change to a loan's principal, interest, late fee, returned payment fee or skip tracing fee balance (the last two: `ReturnedFeeChange`, `SkipTraceFeeChange`, built 2026-11-19), written
in the same database transaction as the change. **Rows are only ever added**: never edited or deleted, by
anyone. A correction is a new row. The cash/non-cash report ([09](09-reports.md)) checks the balances
against it every day.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanTransactionId` | bigint identity PK | ✔ | Increases in posting order. Snapshots record the last one they include. When it was written is the standard `CreatedAtUtc` |
| `LoanId` | int FK | ✔ | |
| `TransactionType` | varchar(10) | ✔ | See below |
| `PrincipalChange` | decimal(19,2) | ✔ | Change to what the borrower owes: + increases it, − reduces it |
| `InterestChange` | decimal(19,2) | ✔ | Same sign rule |
| `LateFeeChange` | decimal(19,2) | ✔ | Same sign rule, on `LateFeeAssessed − LateFeePaid − LateFeeWaived` (a waiver is a negative change) |
| `EffectiveDate` | date | ✔ | The day it counts for (a backdated payment's date, an interest day) |
| `PaymentId` | int FK | | For `PAYMENT`, `REVERSAL` and `RECALC` rows caused by a payment |
| `AccrualRunId` | int FK | | For `INTEREST` rows written by the nightly job |
| `LoanLateFeeId` | int FK | | For `LATEFEE` and `FEEWAIVE` rows (the installment's late fee, Q-113) |
| `Note` | nvarchar(200) | | e.g. which payment's split a `RECALC` row corrects |

| Type | Cash? | Written when |
|------|-------|-------------|
| `LOAD` | Non-cash | A loan is loaded (opening principal) |
| `PAYMENT` | Cash | A payment is posted: its interest, late fee and principal split |
| `REVERSAL` | Cash | A payment is reversed: the opposite of its split at the time |
| `INTEREST` | Non-cash | Interest is accrued (the nightly job, or payment posting bringing interest up to date) |
| `RECALC` | Non-cash | A backdated payment or a reversal recalculated earlier interest days and payment splits: the net difference, worked out row by row from each recalculated row's old and new amounts |
| `LATEFEE` | Non-cash | A late fee is charged (Phase 7) |
| `FEE` ⚠ | Non-cash | A returned-payment or skip-tracing fee is charged (LoanFee, Q-137 – Q-139) |
| `FEEWAIVE` | Non-cash | A late fee is waived (Q-34, Phase 7). A waived fee no longer counts toward the program's `LateFeeLifetimeMaximum` (Q-113a) |
| `ADJUST` | Non-cash | A recorded balance correction with a reason (later) |

Only the code that changes balances writes these rows. Staff can view them (on the loan, and through the
report) and can never change them.

## LoanBalanceSnapshot ✅ (Q-83)

Each loan's balances at the end of each business day, taken by the end-of-day job. Never changed.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `BusinessDate` | date | ✔ | PK with `LoanId` |
| `LoanId` | int FK | ✔ | |
| `PrincipalBalance` | decimal(19,2) | ✔ | |
| `InterestBalance` | decimal(19,2) | ✔ | The loan's `InterestAccrued` (unpaid interest) |
| `LateFeeBalance` | decimal(19,2) | ✔ | `LateFeeAssessed − LateFeePaid − LateFeeWaived` |
| `ReturnedFeeBalance` / `SkipTraceFeeBalance` | decimal(19,2) | ✔ | ✅ (Q-138, built 2026-11-19) The returned payment fee and skip tracing fee balances, checked against the journal like the late fee balance (an advice names the balance `RETURNED` or `SKIPTRACE`) |
| `LenderId` | int FK | ✔ | Copied so the per-lender report needs no joins |
| `LastLoanTransactionId` | bigint | ✔ | This loan's latest journal row the balances include; the next day's check starts after it. Kept per loan because two loans' saves can finish out of row-number order, but one loan's can't (its row version makes an overlapping save fail) |

## CashNonCashRun and CashNonCashAdvice ✅ (Q-83)

**CashNonCashRun:** one row per business day.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `CashNonCashRunId` | int identity PK | ✔ | |
| `BusinessDate` | date | ✔ | Unique |
| `CutoffAtUtc` | datetime2 | ✔ | The moment the day ended |
| `LastLoanTransactionId` | bigint | ✔ | The last journal row included in this day; the next day starts after it |
| `StartedAtUtc` / `CompletedAtUtc` | datetime2 | ✔ | The run, its snapshots and its advices are saved together or not at all, so there is no half-finished run. A day with no run row wasn't checked, and the report says so |
| `PreviousBusinessDate` | date | | The run it was compared with. Usually the day before; earlier if the job missed days, and then the comparison covers all of them |
| `IsBaseline` | bit | ✔ | The first run ever: it only records balances, because loans loaded before the journal existed have no transactions to compare |
| `LoanCount`, `AdviceCount` | int | ✔ | |

**CashNonCashAdvice:** one row per loan and balance that didn't add up.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `CashNonCashAdviceId` | int identity PK | ✔ | |
| `CashNonCashRunId` | int FK | ✔ | |
| `LoanId`, `LenderId` | int FK | ✔ | |
| `Balance` | varchar(10) | ✔ | `PRINCIPAL`, `INTEREST` or `LATEFEE` |
| `AdviceType` | varchar(20) | ✔ | `NO_TRANSACTION`, `NO_BALANCE_CHANGE`, `AMOUNT_DIFFERS` |
| `BalanceChange` | decimal(19,2) | ✔ | Today's snapshot − yesterday's |
| `TransactionTotal` | decimal(19,2) | ✔ | Sum of the day's journal rows |
| `Difference` | decimal(19,2) | ✔ | `BalanceChange − TransactionTotal` |
| `Status` | varchar(10) | ✔ | ✅ `OPEN` or `REVIEWED` |
| `ReviewNote` | nvarchar(1000) | | ✅ Required to mark it reviewed: what caused it |
| `ReviewedByUserId` / `ReviewedAtUtc` | int FK / datetime2 | | ✅ |

---

## LoanDelinquencyAction ✅

One row each time a late-schedule step fires on a loan.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanDelinquencyActionId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `DelinquencyStepId` | int FK | ✔ | → LoanProgramDelinquencyStep |
| `ActionCode` | varchar(10) | ✔ | Copied from the step, so history still reads correctly if the schedule changes later |
| `DelinquencyDueDate` | date | ✔ | The loan's `NextPaymentDueDate` when the action was triggered |
| `DaysLateWhenTriggered` | int | ✔ | |
| `TriggeredDate` | date | ✔ | When the system created the action |
| `CountsAsFired` | bit | ✔ | ✅ (Q-86) 1 while this firing keeps the step "done" on the loan. The nightly job sets it to 0 when `DaysPastDue` falls below the step's `DaysLate` (the step is **re-armed**). The row stays as history |
| `Status` | varchar(10) | ✔ | `PENDING`, `DONE`, `FAILED`, `CANCELLED` (cancelled if the loan becomes current first, or the step is re-armed before staff finish it) |
| `CompletedDate` | date | | |
| `CompletedByUserId` | int FK | | For staff calls. `SYSTEM` user for automatic actions |
| `Outcome` | varchar(20) | | Calls: `CONTACTED`, `LEFT_MSG`, `NO_ANSWER`, `BAD_NUMBER`. Email/letter: `SENT`, `BOUNCED` |
| `LateFeeAmount` | decimal(19,2) | | ✅ (Q-113) Not used for fees any more; late fees are in LoanLateFee, one per missed installment. Left out of the first Phase 7 build |
| `AttemptCount` | tinyint | ✔ | ✅ (Q-87) How many times the action has been tried: 1, or 2 after its one retry |
| `Notes` | nvarchar(1000) | | |

**Rolling delinquency ✅ (Q-86).** The schedule is measured by **days late**, not by due date, so a payment
that moves `NextPaymentDueDate` forward while the borrower is still behind doesn't restart it. Each night, for
every loan with `DaysPastDue` > 0 **and `AmountPastDue` above the program's `MinimumPastDueAmount`** (Q-111; a
loan at or below it is treated like `DaysPastDue` = 0, so all its steps are re-armed) (modeled on HELMS):
1. **Re-arm:** for each fired step (`CountsAsFired` = 1) whose `DaysLate` is **above** today's `DaysPastDue`, set
   `CountsAsFired` = 0 (and cancel it if still `PENDING`).
2. **Fire:** for each active step with `DaysLate` ≤ `DaysPastDue` and no row with `CountsAsFired` = 1 for the
   loan and step, create the action. (Late fees are **not** charged here: they are per missed installment,
   see LoanLateFee.)
Example: steps at 10, 15, 20, 30 and 60 days. A loan at 65 days pays once and drops to 35: the 10 to 30 day
steps stay done (no second email), the 60-day step is re-armed and fires again when the loan reaches 60 days.
A borrower who catches all the way up (`DaysPastDue` = 0) has every step re-armed, so a later missed payment
starts the schedule from the first step.
*Edge case, to confirm:* HELMS also re-arms a step when days late **equal** its `DaysLate` and sends it again
the same night. Pegasus re-arms only when strictly below, so the two differ only on that exact day.

Unique on (`LoanId`, `DelinquencyStepId`) **where `CountsAsFired` = 1** (a filtered index, so use `sqlcmd -I`).
`DelinquencyDueDate` is kept for history only.

**Retrying ✅ (Q-87): a failed action is tried again once.** The retry reuses the same row (so the
once-per-due-date rule still holds), adds 1 to `AttemptCount`, and keeps the first attempt's outcome in `Notes`.
If the retry fails too, the action stays `FAILED`. ⚠ *Assumed, to confirm, what counts as failed:*
- **Email** that couldn't be sent or `BOUNCED`: resent by the next nightly run.
- **Call** with `NO_ANSWER`: back in the call queue the next business day. `CONTACTED` and `LEFT_MSG` are done.
  `BAD_NUMBER` isn't retried, because the same number would fail again; staff fix the phone number instead.
- **Letter** that couldn't be produced: produced again by the next nightly run. Returned mail is handled by Q-33.
- No retry once the borrower has caught up: the action is `CANCELLED` instead.

### Late-schedule emails and letters ✅ (decided 2026-11-18, Q-149; built the same day)

The nightly delinquency job also runs the contact steps (`EMAIL` and `LETTER`) of the late schedule, with the rolling
rule of Q-86 above. `CALL` steps create their action row as `PENDING` and wait for the staff call queue (below).

- **Firing.** Each night a loan that is delinquent (Q-111) and has no open or confirmed identity theft claim is checked step
  by step: a step with `DaysLate` ≤ the loan's `DaysPastDue` and no row with `CountsAsFired` = 1 creates an action (`PENDING`,
  `CountsAsFired` = 1, `AttemptCount` 0). A loan that isn't delinquent counts as 0 days late, so every step is re-armed.
  Re-arming sets `CountsAsFired` = 0 and cancels an action still `PENDING`.
- **Who.** The **borrower and the cosigner** each get their own email or letter, printed with their own role code (B, C).
  References never do. One action covers the step; each person is one delivery row (below).
- **Email.** The step's email template (plain text; subject and body with `{merge fields}`) is sent through the shared mail
  server (Email Server Settings). No email address on file: that person's delivery is `SKIPPED` ("No email address on file").
- **Letter.** The step's late-letter template (a hot-fielded PDF, channel `N`) is filled and flattened for the person, saved as a
  `GeneratedLetter` (`READY`), and written to the print folder (`Letters:PrintFolder`, Q-48; with no folder it is kept in the database
  only, like disclosures). The person's primary mailing address is used (else the first). **No address, or one marked returned
  mail: that delivery is `SKIPPED` with the reason and no email is sent in its place** (decided 2026-11-18; Q-33's substitute email
  and staff call wait for the call queue and a fallback email, Q-149).
- **Result.** The action is `DONE` when every delivery is `SENT` or `SKIPPED` and at least one was `SENT`. If no one could be
  reached (all `SKIPPED`), it is `FAILED` with the reasons in `Notes` and **isn't retried**, so staff can find it and fix the
  address or email. A delivery that couldn't be sent or produced is `FAILED`; the action is `FAILED` with `AttemptCount` 1, and the
  next night's run **tries those deliveries once more** (Q-87), then `AttemptCount` is 2 and it stays `FAILED` if it fails again.
  Only the people who didn't get it are tried again. `Notes` lists who got it.
- **Dry run** (`--dry-run`) sends and saves nothing; it lists what would be sent.

**LoanDelinquencyDelivery** (one row for each person a step's action was meant for; never deleted)

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanDelinquencyDeliveryId` | int identity PK | ✔ | |
| `LoanDelinquencyActionId` | int FK | ✔ | |
| `PersonId` | int FK | ✔ | Borrower or cosigner |
| `RoleCode` | char(1) | ✔ | `B` or `C`, as printed |
| `Channel` | char(1) | ✔ | `E` email, `N` letter |
| `Status` | varchar(10) | ✔ | `SENT`, `FAILED`, `SKIPPED` |
| `Detail` | nvarchar(300) | | Why it was skipped or failed; the address emailed (never a bank or SSN value) |
| `GeneratedLetterId` | int FK | | The letter made, for a letter delivery |
| `AttemptedAtUtc` | datetime2 | ✔ | The last try |

**Late-letter and email merge fields.** The names in the list under CorrespondenceTemplate. A late-letter PDF uploaded with a field
name not on that list is refused; an email template with an unknown `{name}` is refused. Each must include `AccountNumber`,
`LoanNumber` and `RoleCode`. `LateFeeAmount` is the late fees the loan still owes (assessed less paid and waived), `OtherFeesAmount` the returned payment and skip tracing fees it owes (✅ 2026-11-20); `ScheduledPayment` is the
payment for the next due date; `BorrowerCallCenterPhone` is the lender's.

### Call queue ✅ (decided 2026-11-18, Q-87, Q-150; built the same day)

A `CALL` step of the late schedule creates a `PENDING` action when a loan reaches it (above). The **Call Queue** page lists the
`PENDING` calls, oldest first (then the most days late), for loans that are still active and aren't under an open or confirmed
identity theft claim. Each row shows the loan, the borrower, the phone numbers of the borrower and cosigner, the step, the days and
amount past due now, and how many tries it has had. Staff call, then **record the outcome**:

| Outcome | What it does to the action |
|---------|----------------------------|
| `CONTACTED` | `DONE` |
| `LEFT_MSG` | `DONE` |
| `NO_ANSWER` | The first time: `FAILED` with `AttemptCount` 1, and **the nightly job puts it back in the queue** (`PENDING`) while the loan is still late (Q-87's one retry). The second time: `FAILED`, `AttemptCount` 2, no more |
| `BAD_NUMBER` | `FAILED`, `AttemptCount` 2, **not retried** (the same number would fail again): staff fix the phone number on the People page |

Recording sets `Outcome`, `CompletedDate` (the business date), `CompletedByUserId` (the staff member) and optional `Notes`
(a second attempt's note is added after the first). A call whose loan catches up is cancelled by the nightly job like any other
action (Q-86); one already recorded can't be recorded again. The **Delinquency Actions** page lists every action (email, call, letter)
with filters for loan number, action, status and dates, and the loan's **Delinquency** tab shows the loan's own. Both are read-only:
only the call outcome is recorded, on the Call Queue page. Permissions are those of the **Delinquency Action** fields:
**Status** and **Outcome** need **U** to record a call.

## LoanLateFee ✅ (Q-113, decided 2026-11-13; details in Q-126)

One row per **missed installment** that was charged a late fee. A loan is charged at most one fee for each due date,
so if April's payment is deemed late, nothing more is charged until May's payment is deemed late.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanLateFeeId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `InstallmentDueDate` | date | ✔ | The due date that was missed. **Unique with `LoanId`**: one fee per installment, ever |
| `DelinquencyStepId` | int FK | ✔ | The program's fee step (**Assess late fee** ticked) |
| `DaysLateWhenAssessed` | int | ✔ | Today − `InstallmentDueDate` on the night the fee was charged |
| `ScheduledPayment` | decimal(19,2) | ✔ | The loan's scheduled payment that night |
| `PartialDeducted` | decimal(19,2) | ✔ | The positive `PartialPaymentAmount` taken off the base. Only the **oldest** missed installment gets it; every later one is 0 |
| `BaseAmount` | decimal(19,2) | ✔ | `ScheduledPayment − PartialDeducted` (never below 0). What a `P` fee is a percentage of. Not used by an `F` fee (Q-126c) |
| `FeeBeforeLimits` | decimal(19,2) | ✔ | The fixed amount, or percent × `BaseAmount`, rounded to the cent (Q-45) |
| `FeeAmount` | decimal(19,2) | ✔ | After the program's minimum and maximum and the lifetime cap (Q-113a). What was charged. May be 0 if the cap is used up, and then no journal row is written |
| `AssessedDate` | date | ✔ | The business date of the nightly run |
| `WaivedAmount` | decimal(19,2) | ✔ | ✅ (2026-11-18) The part of `FeeAmount` staff have waived (the sum of its waivers that aren't reversed). Default 0. System-set, never typed in |

Example (a $100 monthly payment, a $10 partial, a 5% fee at 30 days late): April's installment reaches 30 days late.
April's base is $100 − $10 = **$90**, so the fee is 5% × $90 = $4.50. A month later May's installment reaches 30
days late: May's base is the **full $100** (not $200, not $190), so the fee is $5.00. April is never charged again.

Each night, for every delinquent loan (days past due above 0, amount past due above the program's
`MinimumPastDueAmount`, Q-111) whose program has a fee step, not for a payment due during an SCRA benefit (below) and not on a loan under an identity-theft
claim (Q-78): for each missed due date, oldest first, with days late (today − that due date) ≥ the fee step's
`DaysLate` and no `LoanLateFee` row yet, charge the fee and write a `LATEFEE` journal row (non-cash) that adds to
`LateFeeAssessed`. The oldest missed installment is the one `NextPaymentDueDate` points at.

**Built 2026-11-18 (the first slice of Phase 7, `Sls.Jobs.Delinquency`; the late-schedule emails and letters came the same day, below):** the job also keeps `DaysPastDue`,
`AmountPastDue` and `DateOfFirstDelinquency` up to date. Until the rest of Phase 7 is built: the **fee step is the
late-schedule step with the action `LATEFEE`** (the `AssessLateFee` box on contact steps, Q-85, is not built yet); a fee
is not charged on a loan with an open or confirmed identity theft claim; **the SCRA benefit came later the same day, below**. (Fee waivers
came later the same day, below.) The program fields
`MinimumPastDueAmount` and `LateFeeLifetimeMaximum` were added to the Loan Programs page the same day.

### Late fee waivers ✅ (Q-34, Q-113a, Q-126e; decided and built 2026-11-18, Q-151)

Staff can **waive a late fee**: the borrower no longer owes it. It is a **recorded waiver with a reason**, never an edit to the balance.

- **Who.** Staff given **Loan Late Fee Waiver › Add new records** (its own permission, Q-34). There is **no dollar limit**: one
  permission covers any amount (decided 2026-11-18).
- **How much.** **Any amount up to what is still owed on that fee**: the fee's `FeeAmount` less what has already been waived, and no more
  than the loan's late fee balance now (`LateFeeAssessed − LateFeePaid − LateFeeWaived`). A fee the borrower has already **paid** can't be
  waived, because payments pay late fees first and the balance is then 0. A **reason is required** (up to 200 characters).
- **What it changes** (in one save): a `LoanLateFeeWaiver` row; `LoanLateFee.WaivedAmount` goes up; `Loan.LateFeeWaived` goes up; a
  `FEEWAIVE` journal row of **minus** the amount (non-cash) is written on the business date. The loan's **late fee balance falls**, so
  payoffs, bills, the cash / non-cash check and the nightly snapshot all use `LateFeeAssessed − LateFeePaid − LateFeeWaived`.
- **The lifetime cap.** A waived fee **frees room** under the program's `LateFeeLifetimeMaximum` (Q-113a): the amount counted against the
  cap is `LateFeeAssessed − LateFeeWaived`.
- **Never charged again.** A waived installment stays in `LoanLateFee`, so the nightly job never charges that missed payment a second
  time (Q-126e), although the freed cap room can be used by later missed payments.
- **Undoing a waiver** (decided 2026-11-18): staff with **Loan Late Fee Waiver › Is Reversed** = U can reverse it, with a reason. The fee comes
  back: `WaivedAmount` and `LateFeeWaived` go down and a `FEEWAIVE` row of **plus** the amount is written. A waiver is reversed once.

**LoanLateFeeWaiver** (never deleted)

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanLateFeeWaiverId` | int identity PK | ✔ | |
| `LoanLateFeeId` | int FK | ✔ | The installment's fee |
| `Amount` | decimal(19,2) | ✔ | More than 0 |
| `Reason` | nvarchar(200) | ✔ | Why it was waived |
| `WaivedDate` | date | ✔ | The business date |
| `IsReversed` | bit | ✔ | Default 0. Set by staff with the permission |
| `ReversedDate` | date | | |
| `ReversalReason` | nvarchar(200) | | Required with a reversal |

Who waived it and when are the standard `CreatedByUserId` / `CreatedAtUtc` columns. Waivers show on the loan's **Delinquency** tab (a

### SCRA benefit on a loan ✅ (Q-92, Q-93e; decided and built 2026-11-18, Q-152)

When a servicemember **asks** (written notice and a copy of orders, Q-92), staff record an **SCRA benefit on the loan**. It is **not**
started by a DMDC check (Q-105), which stays information on the person (R-92). Decided 2026-11-18:

- **Per loan.** Only the borrower qualifies, and only for service that began **after the loan was opened** (before that it was a
  scholarship, not a loan), so staff add the benefit to each loan that qualifies. A benefit whose start date is on or before the loan's
  open date is refused.
- **What it does today: late fees stop.** A missed payment whose **due date falls within the benefit** (its start date through its end
  date, or with no end date, onward) is **never charged a late fee**. A payment missed *before* the start date is still charged, even if its
  fee day falls inside the benefit. The late-schedule emails, letters and calls **carry on** (Q-92). Payments and ACH carry on.
- **Fees already charged.** The benefit can start before staff record it, so fees may already have been charged for payments due in
  the period. Saving the benefit **tells staff how many and how much**, and the loan's **Late fees** list marks each one *due during an SCRA
  benefit*. Staff then **waive** them with the waiver tool (above) if they should not stand; **nothing is waived automatically**.
- **The 6% cap is not built** (Q-93a, d, Q-152): it needs the interest above 6% forgiven back to the start of active duty and a lower
  payment, and today's programs charge 5.125%, so it only matters for a rate above 6%. The benefit is recorded now so the cap can follow it.
- **Rules for a benefit:** start date not in the future; end date (if any) not before the start; **no two benefits on one loan overlap**;
  the date the written request arrived is required (not in the future). Ending a benefit sets its end date. One entered by mistake is
  **cancelled** with a reason, and then counts for nothing. Benefits are never deleted.

**LoanScraBenefit**

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanScraBenefitId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `StartDate` | date | ✔ | When the benefit starts (when active duty began). After the loan's open date. Fixed once added |
| `EndDate` | date | | Empty = still in effect. Not before the start date |
| `RequestedDate` | date | ✔ | When the servicemember's written request arrived |
| `Note` | nvarchar(300) | | For example *Orders received 2026-11-02, copy kept* |
| `IsCancelled` | bit | ✔ | Default 0. A cancelled benefit counts for nothing |
| `CancelReason` | nvarchar(200) | | Required with a cancellation |

Who recorded it and when are the standard `CreatedByUserId` / `CreatedAtUtc` columns. Permissions are **Loan Scra Benefit › Add new records**
to add one and **End Date** / **Is Cancelled** = U to end or cancel it. It is on the loan's **Delinquency** tab, under **SCRA benefit**.
**Late fees** list with **Waive** and **Undo** buttons), in the **Financial updates** report and on the cash / non-cash report.

---

## LoanCreditReportHistory ✅

One row per loan per monthly Metro 2 reporting cycle. It's a snapshot of what was reported to the bureaus.
At least the **most recent 24 months** are always kept, because they make up the Metro 2 24-month
Payment History Profile. Rows are never edited once reported. Corrections are new rows.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanCreditReportHistoryId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `ReportingMonth` | date | ✔ | First day of the month reported |
| `DateOfAccountInformation` | date | ✔ | The "as of" date of the reported data |
| `AccountStatusCode` | char(2) | ✔ | Metro 2 code, e.g. `11` current, `71` 30–59 days late, `13` paid/closed |
| `PaymentRating` | char(1) | | Required with certain status codes |
| `PaymentHistoryProfile` | char(24) | ✔ | 24 characters, one per month, most recent first, e.g. `0001000000000000BBBBBBBB` |
| `CurrentBalance` | decimal(19,2) | ✔ | Metro 2 reports whole dollars. The file builder rounds |
| `AmountPastDue` | decimal(19,2) | ✔ | |
| `ScheduledMonthlyPayment` | decimal(19,2) | ✔ | |
| `ActualPaymentAmount` | decimal(19,2) | ✔ | |
| `DateOfFirstDelinquency` | date | | |
| `DateOfLastPayment` | date | | |
| `SpecialCommentCode` | varchar(2) | | |
| `ComplianceConditionCode` | varchar(2) | | e.g. `XB` when an account is disputed |
| `ConsumerInformationIndicator` | varchar(2) | | Bankruptcy and similar |
| `Metro2FileId` | int FK | | The file the row was sent in |

Unique on (`LoanId`, `ReportingMonth`).

### Metro2File
| Column | Type | Notes |
|--------|------|-------|
| `Metro2FileId` | int identity PK | |
| `LenderId` | int FK | One file per lender per cycle |
| `ReportingMonth` | date | |
| `CycleNumber` | varchar(2) | Header field |
| `CreatedAtUtc` | datetime2 | |
| `RecordCount` | int | |
| `Status` | varchar(10) | `BUILT`, `SENT`, `ACCEPTED`, `REJECTED` |

---

## SCRA check with the Department of Defense ✅ (Q-105, R-58 – R-60)

Like HELMS's SCRACERT and SCRARETURN jobs (programs SLBSRREQ, SLBSRQSP and SLBSRRET). Pegasus makes a
**request file** of borrowers; staff upload it to the DoD's SCRA website (Defense Manpower Data Center, DMDC),
download the **return file** DMDC sends back, and load it into Pegasus. Each borrower's result is **saved on
the person** and shown on the People page, and the active duty matches are listed on a report. A match
**doesn't start the SCRA benefit**: that still happens when the servicemember asks (Q-92). The saved DMDC
certificate ID can be the proof staff record for that request (Q-93 (c)).

**Who is sent:** every person who is the **borrower** (Q-92: only the borrower qualifies) on at least one loan
that is `ACTIVE`, or that was **paid off** within the last `ScraPaidOffDays` days (a setting, like HELMS's
SCRACERT_0BALDAYS). One record per person, however many loans. A person with no SSN on file can't be sent and
is listed as a problem.

**Status date:** each record asks DMDC for the borrower's status **as of the day the file is made** (Q-105). The
return also gives the active duty start and end dates, so staff can see whether service began after the loan
opened (Q-92).

**When:** on request, from the **SCRA Checks** page. Sending and receiving the files is done by staff on the
DMDC website: Pegasus doesn't connect to it.

### Request file

Fixed-width text, one 119-character record per line (CRLF), as HELMS's copybook SLCFSRQ3. A file holds at most
`ScraMaxRecordsPerFile` records (a setting, like HELMS's SCRACERT_RECCOUNT); more people make more files,
numbered 1, 2, 3... Each file ends with a line `EOF`, as HELMS's split program wrote.

| Positions | Field | Value |
|-----------|-------|-------|
| 1–9 | SSN | 9 digits |
| 10–17 | Date of birth | `CCYYMMDD`; spaces if not on file |
| 18–43 | Last name | 26 characters |
| 44–63 | First name | 20 characters |
| 64–91 | Customer record ID | 28 characters: Pegasus's key for matching the return back, `SCRA` + the check number (6 digits) + `-` + account number, e.g. `SCRA000012-0000000018`. No SSN |
| 92–99 | Active duty status date | `CCYYMMDD`: the day the file was made |
| 100–119 | Middle name | 20 characters: the middle initial |

Names are upper case, with letters other than A–Z changed to their plain form (É → E) and anything but letters,
spaces, hyphens and apostrophes removed.

**The file holds full SSNs, so it's never saved.** Pegasus saves who is in each check; the file is built from
the encrypted SSNs each time it's downloaded, until the return is loaded. Each download writes a "viewed SSN"
row to the audit log for every person in it.

### Return file

Fixed-width text, one record per line, as HELMS's copybook SLCFSRT3. Lines starting `EOF` are skipped. The
return file isn't saved either (it holds SSNs).

| Positions | Field | Saved as |
|-----------|-------|----------|
| 1–9 | SSN | Checked against the person's SSN (by its one-way hash), not saved |
| 10–17, 18–43, 44–63 | Date of birth, last name, first name | Not saved (already on the person) |
| 64–91 | Customer record ID | Finds the person in the check |
| 92–99 | Active duty status date | |
| 101 | On active duty on the status date | `ActiveDuty`: `Y`, `N`, or `Z` (DMDC can't tell) |
| 102 | Left active duty within 367 days before it | `LeftActiveDuty` |
| 103 | Notified of a future call-up to active duty | `FutureCallUp` |
| 104–111 | Active duty end date | `ActiveDutyEndDate` |
| 112 | Match code | `MatchCode` |
| 113 | Error code (`9` = no error) | `ErrorCode` |
| 114–121 | Match date | `MatchedOn` |
| 122–129 | Active duty start date | `ActiveDutyStartDate` |
| 130–137, 138–145 | Future call-up start and end dates | `CallUpStartDate`, `CallUpEndDate` |
| 146–147, 148–149 | Service component; call-up service component | `ServiceComponent`, `CallUpServiceComponent` |
| 150–169 | Middle name | Not saved |
| 170–184 | Certificate ID | `CertificateId` |

Dates of all zeros or spaces are saved as empty. Each record's **outcome**, as HELMS's report decided it:

| Outcome | When |
|---------|------|
| `ERROR` | The error code isn't `9` |
| `MILITARY` | Any of positions 101–103 is `Y` |
| `NONE` | Positions 101–103 are `NNN` or `ZZZ` |
| `UNKNOWN` | Anything else |

A record whose customer record ID isn't in the check, or whose SSN doesn't match that person, isn't saved and is
listed as a problem (HELMS: "BORROWER NOT FOUND"). A return can come back in several files; each is loaded on
its own. A person already returned in that check isn't changed again.

### ScraCheck

One request: who was sent, and what came back.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `ScraCheckId` | int identity PK | ✔ | The check number in each customer record ID |
| `StatusDate` | date | ✔ | The active duty status date asked about: the day it was made |
| `PersonCount` | int | ✔ | |
| `FileCount` | int | ✔ | |
| `Status` | varchar(10) | ✔ | `MADE` (files can be downloaded), `RETURNED` (at least one return file loaded; no more downloads) |
| `LastReturnLoadedAtUtc` | datetime2 | | |

### ScraCheckPerson

One row per person in a check, with DMDC's answer once the return is loaded.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `ScraCheckPersonId` | int identity PK | ✔ | |
| `ScraCheckId` | int FK | ✔ | |
| `PersonId` | int FK | ✔ | Unique with `ScraCheckId` |
| `FileNumber` | smallint | ✔ | Which request file the person is in |
| `CustomerRecordId` | varchar(28) | ✔ | Unique |
| `Outcome` | varchar(10) | | Empty until returned: `MILITARY`, `NONE`, `UNKNOWN`, `ERROR` |
| `ReturnedAtUtc` | datetime2 | | |
| `ActiveDuty`, `LeftActiveDuty`, `FutureCallUp` | char(1) | | `Y`, `N` or `Z`, as returned |
| `ActiveDutyStartDate`, `ActiveDutyEndDate` | date | | |
| `CallUpStartDate`, `CallUpEndDate` | date | | |
| `ServiceComponent`, `CallUpServiceComponent` | varchar(2) | | As returned |
| `MatchCode`, `ErrorCode` | char(1) | | As returned |
| `MatchedOn` | date | | |
| `CertificateId` | varchar(15) | | DMDC's certificate, for the proof of service |

*Assumed, confirm (2026-11-09):* `ScraPaidOffDays` 365 and `ScraMaxRecordsPerFile` 250,000 to start (HELMS's
values weren't given); upload and download are manual on the DMDC website; the request file ends with `EOF` as
HELMS's did; the meaning of each match and error code is shown as DMDC sends it, until we have DMDC's current
file guide.

---

## EmailServerSetting ✅

The mail server this system uses to send emails itself. ✅ **One server, shared by all lenders.** This is
the servicer's infrastructure. It is a **single-row** table.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `EmailServerSettingId` | int identity PK | ✔ | Only one row allowed |
| `SmtpHost` | nvarchar(255) | ✔ | Server address, e.g. `smtp.nelnet.net` |
| `SmtpPort` | int | ✔ | e.g. `587` |
| `UseTls` | bit | ✔ | Default on |
| `Username` | nvarchar(255) | | The server login ID |
| `PasswordSecretName` | nvarchar(200) | | ✅ The name of the password in the **password vault** (production). The password itself is not stored in the database (Q-47) |
| `PasswordEncrypted` | varbinary | | **Development only**, used until the vault is set up. Encrypted. Can be set but never read back on the screen, through the API or in logs |
| `FromAddress` | nvarchar(254) | ✔ | |
| `FromDisplayName` | nvarchar(100) | | e.g. "Texas Scholarship Loan Servicing" |
| `ReplyToAddress` | nvarchar(254) | | |
| `IsActive` | bit | ✔ | |

## SystemSetting ✅ (R-32, Q-82)

Business decisions that may change over time and apply to the whole system, such as when the business day
ends. One row per setting. Administrators change them on the **Settings** page; every change is in the audit
history.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `SettingKey` | varchar(50) PK | ✔ | e.g. `BusinessDayCutoff` |
| `Value` | nvarchar(200) | ✔ | Stored as text, checked against the setting's type when saved |

Each setting's **type, allowed values, default and description are defined in code**, not in the table. A
setting with no row uses its default, so a new database works without any rows being seeded (only SYSTEM is
seeded by migration). Adding a setting is a small code change. A changed cutoff is used from the next time
the end-of-day job runs: the business day in progress ends at the new time.

| Setting | Type | Default | Meaning |
|---------|------|---------|---------|
| `BusinessDayCutoff` | time (HH:mm) | `00:00` ⚠ (Q-84) | When the business day ends, in the business time zone. Each day starts at the previous day's cutoff. Activity after it counts for the next business day |

The business time zone (Q-65) stays in the application settings, not here: changing it on a running system
would move every date at once.

## CorrespondenceTemplate

The emails and letters that late-schedule steps point to through `TemplateCode`.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `TemplateCode` | varchar(20) PK | ✔ | |
| `Channel` | char(1) | ✔ | `E` email, ✅ (2026-11-18) `N` a **late-schedule letter** (merge field names below; the `LETTER` step uses these), `L` letter, ✅ (Q-89) a letter whose fields are `TILA.*` is the [repayment disclosure](#repaymentdisclosure-q-89), ✅ (Q-97) `B` monthly bill (uses the `Bill.*` field names, see [Bill template fields](#bill-template-fields)) |
| `Description` | nvarchar(200) | | |
| `Subject` | nvarchar(200) | | Email only |
| `Body` | nvarchar(max) | | Email only. Text with merge fields such as `{AccountNumber}`, `{LoanNumber}`, `{RoleCode}`, `{FirstName}`, `{NextPaymentDueDate}`, `{AmountPastDue}` |
| `PdfTemplate` | varbinary(max) | | ✅ Letter only. A **"hot-fielded" PDF**: staff design the letter with named form fields (for example a box named `LastName`). The system fills each field with the matching value |
| `PdfFileName` | nvarchar(200) | | Letter only. The file name it was uploaded as |
| `Version` | int | ✔ | Goes up by 1 each time a new PDF or text is saved. Each GeneratedLetter keeps the exact PDF that was produced, so past letters are never lost |
| `IsActive` | bit | ✔ | |

Rules:
- ✅ **Letters are created by staff** in a PDF editor (for example Adobe Acrobat **Prepare Form**) and uploaded
  on the Templates page.
- When a PDF is uploaded, the system reads its field names and lists them. **Unknown field names are rejected**,
  so a typo like `LastNmae` is caught at upload, not when 500 letters come out with a blank box.
- Every email and letter must include `AccountNumber`, `LoanNumber` and `RoleCode`.
- After the fields are filled, the PDF is **flattened**, so the values can't be edited.

**Merge field names** (the same names are used in email `{braces}` and as PDF field names):
`AccountNumber`, `LoanNumber`, `RoleCode`, `SourceAccountNumber` (blank if the agency didn't send one), `FirstName`, `MiddleInitial`, `LastName`, `AddressLine1`–`3`,
`City`, `StateProvince`, `PostalCode`, `Country`, `LenderName`, `BorrowerCallCenterPhone`,
`NextPaymentDueDate`, `ScheduledPayment`, `AmountPastDue`, `DaysPastDue`, `LateFeeAmount`, `OtherFeesAmount`,
`PrincipalBalance`, `InterestAccrued`, `TodayDate`. The list can grow. Adding a name is a small code change.

## GeneratedLetter

Every letter the system produces, so staff can see exactly what was sent.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `GeneratedLetterId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `PersonId` | int FK | ✔ | Who it is addressed to |
| `TemplateCode` | varchar(20) FK | ✔ | |
| `TemplateVersion` | int | ✔ | |
| `LoanDelinquencyActionId` | int FK | | Set when the letter came from a late-schedule step |
| `PersonAddressId` | int FK | ✔ | The address used |
| `GeneratedAtUtc` | datetime2 | ✔ | |
| `PdfContent` | varbinary(max) | ✔ | The filled, flattened PDF |
| `PrintStatus` | varchar(10) | ✔ | `READY`, `PRINTED`, `MAILED` (Q-48) |

## AppUser, UserFieldPermission, PermissionTemplate, PermissionTemplateField ✅

See [03-security-and-permissions.md](03-security-and-permissions.md). User 1 is **SYSTEM**. It's created by
the first migration in every environment, and it owns rows written by jobs and the loan load API.

## ApiClient ✅

A system allowed to call the API (Q-21): the Loan Load API, and account access (Q-101). Admin-only data; created
and switched from the command line.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `ApiClientId` | int identity PK | ✔ | |
| `Name` | nvarchar(100) | ✔ | Unique, e.g. "Scholarship origination system" |
| `AgencyCode` | varchar(10) | ✔ | ✅ (R-29) The agency this key sends for, e.g. `TXHEF`. Capital letters and digits. Copied onto every loan loaded with the key. Several keys may share a code (a replacement key for the same agency) |
| `KeyHash` | binary(32) | ✔ | Unique. SHA-256 of the API key. The key itself is never stored |
| `KeyPrefix` | varchar(12) | ✔ | First characters of the key, so people can tell keys apart without seeing them |
| `IsActive` | bit | ✔ | Switch a key off without deleting its history |
| `LastUsedAtUtc` | datetime2 | | |
| `CanLoadLoans` | bit | ✔ | ✅ (Q-101) May send new loans. Default on, so keys made before Q-101 keep working |
| `CanViewAccounts` | bit | ✔ | ✅ (Q-101) May read loans, payoff and payments, and the people on them. Default off |
| `CanUpdateContact` | bit | ✔ | ✅ (Q-101) May change a person's email, primary address and phones. Default off |
| `CanUpdateAch` | bit | ✔ | ✅ (Q-101) May sign a loan up for ACH, change its bank account or stop ACH. Default off |
| `AppUserId` | int FK → AppUser | | ✅ (Q-101) The key's own user, made with the key: its changes are saved and audited as this user. Inactive (`AdLogin` `API:<ApiClientId>`), so it can't sign in to the website and has no field permissions. Unique |

### LoanAchAuthorization ✅ (Q-101)

The borrower's online consent to an ACH change sent through the API, kept as proof for NACHA `WEB` entries (Q-73).
One row per sign-up, bank change or stop; never edited or deleted. Staff can only view it.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanAchAuthorizationId` | int identity PK | ✔ | |
| `LoanId` | int FK | ✔ | |
| `ApiClientId` | int FK | ✔ | Who sent it |
| `Action` | varchar(6) | ✔ | `SIGNUP` (wasn't on ACH), `CHANGE` (new bank account), `STOP` |
| `EntryClass` | char(3) | ✔ | Always `WEB` through the API. The ACH file builder (7b) must put WEB and PPD entries in separate batches |
| `AuthorizedAtUtc` | datetime2 | ✔ | When the borrower agreed, as the caller recorded it. Not in the future |
| `IpAddress` | varchar(45) | | The borrower's IPv4 or IPv6 address. Required by the API |
| `AgreementVersion` | nvarchar(50) | | Which ACH agreement text they accepted. Required for sign-up and change |
| `RoutingNumber` | char(9) | | The account authorized (empty for a stop) |
| `AccountLast4` | char(4) | | Last 4 digits only, and none for an account number under 8 digits (same rule as masking). The full number is on the loan, encrypted |

### EmailChangeNotice ✅ (Q-101)

"Your email address was changed", owed to a person's **previous** email after an API caller changed it, so a
borrower finds out if someone else did it. Sent by the email sender once it's built (Phase 7); until then the
rows wait with `SentAtUtc` empty.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `EmailChangeNoticeId` | int identity PK | ✔ | |
| `PersonId` | int FK | ✔ | |
| `ApiClientId` | int FK | ✔ | Who made the change |
| `SendTo` | nvarchar(254) | ✔ | The email address before the change |
| `SentAtUtc` | datetime2 | | Set when sent. Indexed |

## LoanLoadBatch and LoanLoadResult ✅

The batch log: one row per request to the Loan Load API, and one result row per loan in it.

**LoanLoadBatch**
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanLoadBatchId` | int identity PK | ✔ | |
| `BatchId` | varchar(50) | ✔ | The sender's label. Not unique: a retried batch gets a new row |
| `ApiClientId` | int FK | ✔ | Who sent it: the API client, or the agency picked on the Loan Entry page |
| `CreatedByUserId` | int FK | ✔ | (Standard column.) SYSTEM for the API; the staff member for a batch keyed on the Loan Entry page (Q-80) |
| `ReceivedAtUtc` | datetime2 | ✔ | |
| `CompletedAtUtc` | datetime2 | | Null if processing stopped partway |
| `ReceivedCount`, `LoadedCount`, `DuplicateCount`, `RejectedCount` | int | ✔ | |

**LoanLoadResult**
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanLoadResultId` | int identity PK | ✔ | |
| `LoanLoadBatchId` | int FK | ✔ | |
| `Position` | int | ✔ | The loan's place in the batch, from 0 |
| `SourceLoanId` | varchar(50) | ✔ | As sent (blank if missing) |
| `Status` | varchar(10) | ✔ | `LOADED`, `DUPLICATE`, `REJECTED` |
| `LoanId` | int FK | | The loan created, or the existing one for a duplicate |
| `Errors` | nvarchar(max) | | One problem per line, `field: message`. Never contains the values sent |

## AuditLog

| Column | Type | Notes |
|--------|------|-------|
| `AuditLogId` | bigint identity PK | |
| `OccurredAtUtc` | datetime2 | |
| `UserId` | int | |
| `TableName` | varchar(50) | |
| `RecordKey` | varchar(200) | The changed row's key. Composite keys are joined with `|`, e.g. `3|Loan|PrincipalBalance` |
| `FieldName` | varchar(50) | |
| `OldValue` / `NewValue` | nvarchar(max) | Sensitive fields are recorded as `***` only |
| `Action` | char(1) | `I` insert, `U` update, `D` delete, `V` a sensitive value was revealed (no values recorded) |

One row per field: for an update, each changed field (old and new value). For an insert, each filled-in field
(new value). For a delete, each field the row held (old value). So the History tab can show what a new or
deleted row contained, and find a parent's deleted child rows (for example a removed rate entry) through
their parent link.

## FieldHelp ✅ (Q-67)

The text in the **?** help bubble next to a field on the website. One row per field. It isn't edited in the
app: [db/field-help.sql](../db/field-help.sql) loads it and is the master copy (a field missing from the
script loses its bubble when the script runs). It has no standard columns: it's reference text, not
business data, so it isn't audited.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `EntityName` | varchar(50) PK | ✔ | As on the permission grid, e.g. `LoanProgram` |
| `FieldName` | varchar(50) PK | ✔ | e.g. `OnTimePaymentPercent` |
| `HelpText` | nvarchar(1000) | ✔ | Plain text, a sentence or two |

The website reads the table at most every 5 minutes; reload the page (F5) to see new text.

## DataProtectionKeys ✅ (2026-11-03)

The encryption keys for SSNs, driver licenses, bank account numbers and the mail password, so every copy of
the site that uses this database (the developer's PC and the helmsdev02 test copy) can read what the others
encrypted. Each key is itself encrypted with the **key ring certificate**, which only those machines have:
reading this table without the certificate gives nothing usable. It's not in the EF model (so it isn't on the
permission grid, stamped or audited). The application reads and writes it directly, and no page shows it.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `Id` | int identity PK | ✔ | |
| `FriendlyName` | nvarchar(100) | | e.g. `key-a5099c43-…` |
| `Xml` | nvarchar(max) | ✔ | The key, as ASP.NET Core Data Protection writes it, with its secret part encrypted to the certificate |
| `CreatedAtUtc` | datetime2 | ✔ | Default: now |

Keys are added, never changed or deleted. A new one is made about every 90 days; old ones stay so older values
can still be read. Phase 9 replaces this with AWS KMS.

## ACH files: origination, returns and notifications of change ⚠ (R-109 – R-116, proposed 2026-11-20, Q-162 – Q-167)

**Steps 1 (the debit file), 2 (the return side) and 3 (the pages) are built; the daily control totals are built (2026-11-23) except the bank's settled figure (Q-162).** Source: `Reference_Source_code/ACH_Loan_AutoDebit_and_Return_File_Layouts.pdf` (an implementation aid dated 2026-11-20, which itself says to validate against the current Nacha Operating Rules and the bank's implementation guide). The lender's NACHA settings (above) are unchanged; they supply the file and batch header values. Q-72 still holds: Pegasus **writes** the file and the bank's return files are **loaded** into it; sending is outside the system.

**The flow.**
1. **Build (nightly, per lender).** For every loan on ACH whose pull date (a program setting, R-25) is the file's effective entry date, one entry for the loan's scheduled payment, or **one entry per billing group** (R-41). Entries are grouped into debit-only batches by entry class (PPD and WEB apart), company ID, entry description and effective date. **Prenotes** go first when the lender sends them (R-26). The file is checked (R-111), written to the **outbound folder** and recorded. ✅ (answered 2026-11-20, Q-162 b) At Nelnet and for the HELMS clients, files are handed to a **transmissions team** whose software **watches a network folder**, so Pegasus **writes the file into that folder** (under the lender's own subfolder). It is written under a temporary name and **renamed only when complete**, so the watcher never picks up a half-written file. The bank's or the team's **file name pattern** is still to be given (Q-162 b).
2. **Post.** Each debit is posted as a payment (or group payment) on its **effective entry date**, so interest is right, and reversed if returned (Q-75, proposed).
3. **Return file arrives.** ✅ (answered 2026-11-20, Q-162 c) It is **dropped by the transmissions team into a folder Pegasus watches**; a **pickup job** (every few minutes, like the end-of-day job) takes each file that has stopped changing, and staff can also load one by hand. Pegasus checks the envelope, matches each returned entry, reverses the payment, applies the return rule, and lists what it couldn't match (R-112, R-113, R-115).
4. **Notification of change arrives** (in the same or a separate file, Q-162): reviewed, then applied or rejected (R-114).

**Step 1, the debit file, ✅ built 2026-11-20** (the return file, notifications of change, the return rules and the pages are the next steps). What was built, and where it chose among the options above:
- **The bill is the source.** One entry per **ACH bill** (`BillingStatement` of type `A`; a billing group's bill is one entry, R-41), for its **total due cut to what can still be paid** (each loan's payoff on the effective date, summed). The billing run now sets a bill's `AchDebitDate` to the **banking day before** when the pull date is a weekend or Federal Reserve holiday (`BankingDays`: Q-74, proposed, to confirm in Q-165 a), so the date on the bill is the date in the file. Every loan is in a billing group by the time it is billed, so most entries are group entries (`BillingGroupId` set, `LoanId` empty).
- **The run.** `Sls.Jobs.Ach` (nightly, 01:20, after the bills): first posts the debits whose effective date has come, then builds for the **next banking day after the run date** every ACH bill with a debit date up to that day. A bill whose debit date is **more than 5 days past** is **listed, not debited late** (and listed for up to 45 days). A bill no longer on ACH, with an invalid routing or account number, with an inactive loan, or with nothing owed is **skipped with the reason**. A lender missing any NACHA setting gets no file (the missing settings are listed).
- **Posting** (Q-75, proposed): the debit is posted as an **ACH payment (or group payment) effective on the file's effective entry date**. If it can no longer be posted (for example a payment came in and the debit is now more than is owed) the entry becomes `PROBLEM` with the reason, for staff (R-115).
- **Entry class.** **WEB** when the loan's latest ACH authorization is a portal sign-up or change (its consent is linked, Q-101), **PPD** otherwise. Batches are grouped by entry class. TEL isn't written.
- **Balanced file** (R-26): one **offsetting credit** (code 22, to the lender's own account) per batch, service class 200.
- **Trace numbers** are the lender's 8-digit ODFI ID and a 7-digit sequence, one after the last used for that ID; the file ID modifier runs A–Z then 0–9 for a lender's files made the same day.
- **Checks before it is written** (R-111): the file is read back and the records, routing check digits, controls, hashes, totals, trace uniqueness and the multiple of 10 are verified; a file that fails is **not written** and is listed.
- **Saved before written** (R-110): the file (encrypted) and its entries are saved first, then the file is written to `Ach:OutboundFolder` under the lender's code, as `<name>.tmp` and **renamed** when complete. The name is `Ach:FileNamePattern` (default `{lender}_ACH_{date}_{modifier}.ach`; the transmissions team's pattern is still to be given, Q-162 b). A failed write leaves the file saved and flagged on `AchFile.Problem`.
- **Account type.** Pegasus did not store checking or savings, which the transaction code needs, so every loan and billing group gets **`AchAccountType`** (default Checking; the Loans and Billing Groups pages and the API's optional `accountType` set it). Decided 2026-11-20.
- **Prenotes ✅ built 2026-11-23 (R-26, Q-167 a).** For a lender with **Send prenotes** on: (1) the nightly job puts a **$0 prenote** (transaction code **28** checking / **38** savings; an `AchEntry` with `IsPrenote`, no bill, no payment) in the **next file after a sign-up or a bank change**, one per ACH billing group, even if nothing is due; (2) the group's new column **`BillingGroup.AchPrenoteDate`** (the prenote's effective date; empty = not tested) is set when the entry is saved, so a group is prenoted once, and is **cleared whenever the bank details change** (any sign-up or change, the loan's own sign-up for a loan alone in its group, a notification of change applied by staff) **or the group leaves ACH**, so a changed account is tested again; (3) a bill is debited only if the prenote's date plus the lender's **wait (banking days, 3 to 30)** is **on or before the bill's own debit date**; otherwise **that bill is not debited at all** (the job's log lists it as "prenote wait ends …", and later as not debited late) and the next bill is; (4) a **returned prenote** (any code) takes the group off ACH (the rate discount is put back), is listed on ACH Exceptions as **Review**, and nothing is debited until staff fix the bank details and sign the borrower up again, which prenotes the new details. A prenote has no payment to reverse and no fee. A balanced file adds no offsetting credit for a batch of prenotes only. Accounts already on ACH when a lender first turns prenotes on are prenoted too (their next bill is held for the wait). The prenote's wait counts from the prenote's effective date; the date is not recomputed if the lender changes the wait later.
- **Not built yet:** the dry-run's folder check.
- Extra columns the build needed: `AchEntry.BillingStatementId` (unique when set: one entry per bill, ever), `AchEntry.Problem`, and `AchFile.Content` as `varbinary(max)`.

**Step 2, the return side, ✅ built 2026-11-20** (the pages, the return rules page and prenotes are the next step). What was built, and where it chose among the options above:
- **The pickup job** `Sls.Jobs.AchReturns` (every 15 minutes, doing nothing and logging nothing when the folder has no new file) reads `Ach:InboundFolder`. A file is taken only when it has **stopped changing** (`Ach:StableSeconds`, default 60) and isn't a temporary name (`.tmp`, `.part`, `.filepart`, a leading `.` or `~`). A file read is moved to `processed/<date>` (even one already loaded, with a note); a file that couldn't be read or is refused is moved to `error` with a `.reason.txt` beside it. Folders: `Ach:ProcessedFolder` and `Ach:ErrorFolder` default to subfolders of the inbound folder. Files are never deleted.
- **Loading a file** (`AchReturnService.LoadAsync`, also used by staff on the ACH Files page, next step): the lender is found by the file's **company ID and originating DFI ID** (the lender's own), or, failing that, by the trace numbers in it. The exact bytes are kept **encrypted** (`AchFile`, direction `R`), and a file with the same bytes as one already loaded is **not applied again**. A file whose envelope is wrong (record width, the batch and file controls, the entry hash, the debit and credit totals, a returned entry with no addenda) is **refused whole**: recorded `REJECTED` with the reasons, nothing applied. The reader (`NachaReturnFile`) only accepts files of returns and notices; the debit file Pegasus writes is not one.
- **A return** (addenda 99) is matched by **original trace number**. **Reversed** (a payment or a billing group's group payment, as ordinary reversals): reason **Returned**, the bank's code on `Payment.AchReturnCode` and `GroupPayment.AchReturnCode` (new columns), and the program's **returned payment fee** when the rule says so **and** the program charges one (once for a group payment, on the loan with the biggest piece, R-86). Its **amount must equal the debit's**; a different amount is left **for review** with nothing reversed. A debit **not yet posted** is only marked returned (so it is never posted); a trace nobody sent is **unmatched**. The same return (the same return trace, original trace, code and amount) is **applied once, even when it arrives in another file**, and a debit already returned isn't reversed twice. Each return is kept as an `AchReturn` row with its **disposition** (`REVERSED`, `NOTED`, `UNMATCHED`, `REVIEW`, `DUPLICATE`) and the rule's action.
- **The return rules** (`AchReturnRule`, seeded by the migration with the 13 codes of the reference as a **starting point to confirm**, Q-163): **RETRY** (the borrower stays on ACH; the returned debit may be tried again **by staff**, there is no automatic re-debit, because a bill is debited once), **STOPACH** (the loan or billing group is taken **off ACH**, the rate discount put back), **REVIEW** (as STOPACH, **and** listed for staff or Compliance), **NONE**. A code not in the table is treated as REVIEW. The table has **no** "restore the rate discount" column: leaving ACH always puts the discount back (the simplification of 2026-11-20). Seeded: R01 and R09 retry once and charge the fee; R02, R03, R04, R20 stop ACH; R07, R08, R10, R11, R16, R29, R51 review.
- **A notification of change** (addenda 98) is saved `PENDING` (corrected data encrypted) and **changes nothing else**: the debit stays `POSTED`, the payment stands. A person with **Ach Notification Of Change › Status = U** **applies** it, through the same checked paths as the Loans and Billing Groups pages (so the permissions and the audit history, which never shows a bank number in full, are the same), or **rejects** it with a reason. Pegasus applies **C01** (account number), **C02** (routing number), **C03** (both) and **C05** (checking or savings); any other change code can't be applied by Pegasus and is rejected after staff update the details by hand. (This is the review-first answer proposed for Q-164 a.) `AchEntry.Status = CHANGED` is not used.
- **Extra columns the return side and the pages needed:** `ResolvedDate`, `ResolvedByUserId` and `ResolutionNote` on `AchReturn`, `AchEntry` and `AchFile` (staff mark an exception handled, R-115); `AchReturn.Problem`; `AchNotificationOfChange.NoticeTraceNumber`, `RawRecords` (encrypted) and `DuplicateKey` (unique); `AchReturnRule` has no `RestoreRateDiscount`.
- **A sample return file** can be made with `NachaReturnFileSample` (in the domain library) for tests and demos; Pegasus never makes a real one.
- **Not built yet:** the ACH Files, ACH Exceptions and ACH Return Rules pages (the exceptions are queryable but have no page), the reports (a staff re-debit was built 2026-11-23) (prenotes were built 2026-11-23).
- **Retries (staff re-debit) ✅ built 2026-11-23 (Q-163 a, decided with the user).** A returned debit whose **return rule says Retry** (and is not Review) appears on **ACH Exceptions** under **Returned debits that can be retried**, with a **Retry in the next file** button and an optional note (permission **Ach Entry › Retry Requested Date** = U). Rules: (1) the number of tries is the rule's **Retries**, **never more than 2** (Nacha's cap), counted along the chain of retries of one debit (`AchEntry.RetryOfAchEntryId`, unique: a debit is retried once, and the retry may have its own); (2) within **180 days** of the original debit's effective date; (3) the borrower is still on ACH (and, for a prenote lender, the account is tested). **A loan with no billing group can be retried too** (decided 2026-11-24): its debit was saved with the loan, not a group, so the check looks at the loan's own ACH settings and the amount owed on that one loan, and the retry is made for the loan (identified by its loan number). Prenotes are per billing group, so a loan with no group has none to wait for; (4) the **same amount** as the returned debit: if the borrower now **owes less** (they paid another way) the request is **refused**, when asked or when the job runs (then the request is cleared and the reason is in `RetryProblem`, shown on the list); (5) asking sets `RetryRequestedDate`, `RetryRequestedByUserId` and `RetryNote` on the returned entry, and can be **taken back** until the job builds it. The nightly job then makes a **new entry** (no bill; the returned entry's amount and entry class and authorization), in its **own batch** whose company entry description is **RETRY PYMT** (Nacha), in the next file, and posts it on its effective date like any debit. A retry that is returned again follows the same rules. A retry that is returned again is handled like any return, including the returned-payment fee when the rule charges it.
- **AchSettlement (the bank's settled figure, typed in; decided 2026-11-24, Q-162 d).** One row per **lender and effective entry date**: `AchSettlementId` int PK; `LenderId` FK ✔; `EffectiveDate` date ✔; `SettledAmount` decimal(19,2) ✔, **what the bank actually settled** for that lender's debits that day (zero or more); the usual audit columns. **Unique (`LenderId`, `EffectiveDate`).** On the Daily totals panel of the ACH Files page each row shows a **Bank settled** box and a **Difference** (settled less **net expected**); staff type the figure from the bank's report and save; saving again **replaces** it (the audit trail keeps who and when). The date must be one on which Pegasus built a debit file for that lender; the amount is dollars and cents (never more than 2 decimals). A difference other than $0.00 makes the day **Needs a look**. Permissions: the page's `AchSettlement` fields (view the box and difference: **Settled Amount** = I; type and save: **Settled Amount** = U and **Add new records** for the first entry of a day). Pegasus does not read any bank's settlement report; a hook could one day turn a client's report into a small standard file for Pegasus to import (docs/12), not built.

### Folders and the two jobs (✅ answered 2026-11-20, Q-162 b and c)
Files travel by **network folders**, as bills and letters do (`Billing:PrintFolder`, `Letters:PrintFolder`), not by a connection from Pegasus to the bank:

| Setting | What it is |
|---------|------------|
| `Ach:OutboundFolder` | Where built files are written. The transmissions team's software **watches** it and sends the files. One subfolder per lender (by lender code) |
| `Ach:InboundFolder` | Where the transmissions team **drops** the bank's return, notification-of-change and (when the bank package says so, Q-162 d) acknowledgment and reject files. Pegasus watches it |
| `Ach:ProcessedFolder` | Where a loaded file is moved, under the date. **Files are never deleted** |
| `Ach:ErrorFolder` | Where a file Pegasus could not load is moved, with a note of why; it also appears on ACH Exceptions (R-115) |

- **`Sls.Jobs.Ach` (build)**, nightly after the delinquency and billing runs: builds each lender's file for the next effective entry date (R-109 – R-111) and writes it as `<name>.tmp`, then **renames it when complete**, so the watcher never sees half a file.
- **`Sls.Jobs.AchReturns` (pickup)**, every 15 minutes like the end-of-day job (and doing nothing most of the time): takes each file in the inbound folder **whose size and time have not changed for a set time** (a file still being copied is left alone), loads it (R-112 – R-114), then moves it. A file already loaded (same content hash) is moved to processed with a note and not applied again.
- The **ACH Files** page also lets staff **load a file by hand**, the same code path, for a file that arrives another way or a re-run.
- Both folders must be reachable from where the jobs run: a network share on helmsdev02 today, something else on AWS (Q-145, Q-166 d).
- ⚠ Still to give (Q-162): the **file name pattern** the transmissions team's software expects in the outbound folder, and how long a file must be still before it is picked up.

### AchFile
One origination file built, or one return/notification file loaded.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `AchFileId` | int identity PK | ✔ | |
| `LenderId` | int FK | ✔ | |
| `Direction` | char(1) | ✔ | `O` origination (built), `R` return or notification (loaded) |
| `FileName` | varchar(100) | ✔ | The name written, or the name loaded |
| `FileIdModifier` | char(1) | | `O` only: `A` for the lender's first file of the day, then `B`, `C`, … (unique for the same origin, destination and date) |
| `EffectiveEntryDate` | date | | `O` only |
| `EntryCount` | int | ✔ | Type 6 and type 7 records |
| `TotalDebit` | decimal(19,2) | ✔ | `O`: sum of the debits; `R`: sum of the amounts returned |
| `ContentHash` | char(64) | ✔ | SHA-256 of the exact bytes: a file already loaded or built is recognised (R-112) |
| `Content` | varbinary(max) | ✔ | The exact bytes, **encrypted** (R-116), kept for audit and re-download |
| `Status` | varchar(12) | ✔ | `O`: `BUILT`, `DOWNLOADED`; `R`: `LOADED`, `REJECTED` (envelope or totals wrong, nothing applied) |
| `Problem` | nvarchar(500) | | Why a file was refused |

### AchEntry
One Type 6 entry in a built file. **Append-only**; only `Status`, `PaymentId` and `GroupPaymentId` change.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `AchEntryId` | int identity PK | ✔ | |
| `AchFileId` | int FK | ✔ | |
| `LoanId` | int FK | | The loan debited; empty for a group entry |
| `BillingGroupId` | int FK | | Set for a group entry (R-41) |
| `TraceNumber` | char(15) | ✔ | **Unique.** Saved before the file is written; never regenerated (R-110) |
| `EntryClass` | char(3) | ✔ | `PPD` or `WEB` |
| `TransactionCode` | char(2) | ✔ | `27` checking debit, `37` savings debit, `28`/`38` prenote |
| `Amount` | decimal(19,2) | ✔ | 0 for a prenote |
| `IsPrenote` | bit | ✔ | |
| `LoanAchAuthorizationId` | int FK | | For `WEB`: the consent kept as proof (Q-101) |
| `PaymentId` | int FK | | The payment posted for it |
| `GroupPaymentId` | int FK | | The group payment posted for it |
| `Status` | varchar(10) | ✔ | `BUILT`, `POSTED`, `RETURNED`, `CHANGED` (a notification of change was received) |

The bank's routing and account numbers are **not copied** here: they stay on the loan or group and are read when the file is built.

### AchReturn
One returned entry in a loaded file.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `AchReturnId` | int identity PK | ✔ | |
| `AchFileId` | int FK | ✔ | The inbound file |
| `AchEntryId` | int FK | | The debit it was matched to; **empty = unmatched, listed as an exception** (R-115) |
| `OriginalTraceNumber` | char(15) | ✔ | From the return addenda: the key for matching |
| `ReturnTraceNumber` | char(15) | ✔ | The trace of the return entry, kept apart from the original |
| `ReasonCode` | char(3) | ✔ | `R01` … from the return addenda, kept as sent |
| `Amount` | decimal(19,2) | ✔ | |
| `AddendaInformation` | nvarchar(44) | | Raw, kept |
| `DateOfDeath` | date | | Only for death-related returns |
| `RawRecords` | varbinary(max) | ✔ | The type 6 and type 7 records, **encrypted** (they hold the account number) |
| `DuplicateKey` | char(64) | ✔ | **Unique.** Hash of file identity + return trace + original trace + reason code + amount: a repeated item is skipped (R-112) |
| `Disposition` | varchar(12) | ✔ | `REVERSED`, `UNMATCHED`, `REVIEW`, `DUPLICATE` |
| `ReturnRuleAction` | varchar(12) | | The action taken from the return rules table (below) |
| `ProcessedAtUtc` | datetime2 | | |

Reversing the payment is an ordinary reversal (see "Payment"): reason **Returned**, `AchReturnCode` = the reason code, one **returned payment fee** only when the rule and the program allow it (R-86). A group entry reverses the group payment (`GroupPayment.AchReturnCode`, R-41).

### AchNotificationOfChange
A bank's correction for future debits. It never changes a payment.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `AchNotificationId` | int identity PK | ✔ | |
| `AchFileId` | int FK | ✔ | |
| `AchEntryId` | int FK | | Matched by original trace number; empty = exception |
| `ChangeCode` | char(3) | ✔ | `C01` … as sent; the code says which field the corrected data is |
| `CorrectedData` | varbinary(max) | ✔ | **Encrypted**: the corrected routing or account number |
| `Status` | varchar(10) | ✔ | `PENDING`, `APPLIED`, `REJECTED` |
| `ReviewedByUserId`, `ReviewedDate`, `ReviewNote` | | | Who decided, when and why |

Applying one is **controlled**: the code is mapped to the right bank field first, the old and new values are written to the audit history (masked), and a correction whose meaning is unclear is left for review (R-114, Q-164).

### AchReturnRule (control table, a staff page)
One row per return code; **what to do is data, not code** (R-113).

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `ReasonCode` | char(3) PK | ✔ | `R01`, `R02`, … |
| `Description` | nvarchar(100) | ✔ | |
| `Action` | varchar(10) | ✔ | `RETRY` (the debit may be tried again), `STOPACH` (take the loan or group off ACH), `REVIEW` (stop debits and send to staff or Compliance), `NONE` |
| `MaxRetries` | tinyint | | For `RETRY`; limited by the authorization and Nacha's reinitiation rules (Q-163) |
| ~~`RestoreRateDiscount`~~ | | | Dropped 2026-11-20: leaving ACH always puts the rate discount back (Q-76) |
| `ChargeReturnedFee` | bit | ✔ | Charge the program's returned payment fee (R-86) |
| `IsActive` | bit | ✔ | |

Seeded from the reference's list, **as a starting point for staff to confirm** (Q-163): R01 insufficient funds, R02 account closed, R03 no account, R04 invalid account number, R07 authorization revoked, R08 payment stopped, R09 uncollected funds, R10 unauthorized, R11 not in accordance with the authorization, R16 account frozen, R20 non-transaction account, R29 corporate customer not authorized, R51 (unusual for PPD and WEB). A code that is **not in the table** is treated as `REVIEW`.

### Pages and permissions (built 2026-11-20: ACH Files, ACH Exceptions and ACH Return Rules; the details are in docs/05)
- **ACH Files**: per lender, the files built (download once, with a note that it holds bank data) and a place to **load a return file**; each file's entries, returns and problems.
- **ACH Exceptions**: unmatched returns and notices, refused files, `REVIEW` returns and **notifications waiting for review**, oldest first (the **aged exceptions** list, R-115).
- **ACH Return Rules** (admin): the table above.
- **Loans › ACH tab**: the loan's entries and returns, last 4 of the account only.
- Permissions: Ach File (build, load, download), Ach Return (review), Ach Notification Of Change (apply), Ach Return Rule (edit), each separate; a lender's NACHA setting change needs a **second person** (Q-166).
- Every new page, tab and form passes `tools/UiCheck a11y` (R-99).

### Checks that go with it (from the reference's list)
Test cases: checking and savings debits, zero and maximum amounts, several batches, addenda, padding, duplicate file IDs, a bad ABA or account number, **R01, R02, R03, R04, R07, R10 and R11**, notifications of change, a duplicate inbound file, a **partly processed** file, and retransmission. Production controls: reconciled control totals, an alert on unmatched returns, daily settlement balancing and the aged exception report.

## Forgiveness methods, the query, batches and reversal ✅ (R-117 – R-125, decided 2026-11-30, Q-155; not built)

The **added columns** in the first table below are **built** (2026-11-30, migration ForgivenessFoundations; the payment code flag, the program settings and the loan's academic period, with the load API and the pages). The tables, the nightly job, the query and batch pages and the reversal are decided but **not built**.

### Added columns
| Table | Column | Type | Required | Notes |
|-------|--------|------|----------|-------|
| `PaymentApplicationCode` | `IsForgiveness` | bit | ✔ | Default 0. Marks a forgiveness code (R-120): its payments are non-cash and are what the year-end 1099 processing counts (R-125). Fixed once the code has been used. A forgiveness code applies the standard way (late fees → interest → principal) |
| `LoanProgram` | `ForgivenessMethod` | varchar(8) | ✔ | `NONE` (default), `FIXED`, `PERCENT` or `SERVICE` (R-117) |
| `LoanProgram` | `AcademicPeriodRequired` | bit | ✔ | Default 0. When 1 the two period dates below must be filled on the program's loans, and the Loan Load API requires them (R-122) |
| `LoanProgram` | `RefundBasis` | char(1) | | `A` refund all payments made, `F` only the part forgiven (R-103c). Required when `ServiceObligationEnabled` |
| `LoanProgram` | `RefundFees` | bit | ✔ | Default 0. Whether collection costs and fees paid are refunded too |
| `LoanProgram` | `StopPausesTerm` | bit | ✔ | Default 1. Whether the term's end date moves out by the length of a stop (R-103f) |
| `LoanProgram` | `ForgivenessPaymentCode` | varchar(10) FK | | → PaymentApplicationCode. ✅ (built 2026-11-30) The code, marked Forgiveness and active, that the program's forgiveness is posted with. Needed once the program forgives by anything but `NONE`; a batch can't be saved without it |
| `Payment` | `IsForgiveness` | bit | ✔ | ✅ (built 2026-11-30) Default 0. Copied from the code when the payment is posted. A forgiveness is non-cash and isn't a payment by the borrower (see "Posting, reversal and the job") |
| `Loan` | `AcademicPeriodStart` | date | | The **month and year** the grant or scholarship starts, stored as the first day of the month, shown as, for example, *Sep 2025*. Optional unless the program requires it |
| `Loan` | `AcademicPeriodEnd` | date | | The month and year it ends, stored as the first day of that month. Not before the start. The load API takes both as `yyyy-MM` (docs/04 gets the two optional fields when this is built) |

### ForgivenessBatch (new, one per saved list) ✅ built 2026-11-30 (saving, preview, submitting, discarding, the nightly posting and reversal)
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `ForgivenessBatchId` | int identity PK | ✔ | |
| `LoanTypeCode` | varchar(10) FK | ✔ | → LoanProgram (a program's key is its loan type code). A batch is for **one program**, so one method |
| `Method` | varchar(8) | ✔ | `FIXED` or `PERCENT`, copied from the program when saved |
| `Percent` | decimal(9,6) | | For `PERCENT` (of the original principal amount, R-119) |
| `AmountPerLoan` | decimal(19,2) | | For `FIXED`: the same amount for every loan |
| `FilterText` | nvarchar(1000) | ✔ | What the query was filtered by, as text, so the log shows it |
| `Status` | varchar(10) | ✔ | `SAVED`, `SUBMITTED`, `POSTING`, `POSTED`, `REVERSED`, `DISCARDED` (a saved list thrown away: **kept, never deleted**, with `DiscardedByUserId` and `DiscardedAtUtc`) |
| `LoanCount`, `TotalAmount` | int, decimal(19,2) | ✔ | From the preview |
| `Reason` | nvarchar(200) | | Why the batch was made |
| `SubmittedByUserId`, `SubmittedAtUtc` | int FK, datetime2 | | Set on submit. **No second approver** (R-123) |
| `PostedAtUtc` | datetime2 | | When the nightly job finished |
| `ReversedByUserId`, `ReversedAtUtc`, `ReversalReason` | | | Set when the whole batch is reversed (R-124) |

### ForgivenessBatchLoan (new, the saved list)
`ForgivenessBatchLoanId`, `ForgivenessBatchId`, `LoanId`, `BalanceAtSave` decimal(19,2) (the current balance when saved or last checked), `PlannedAmount` decimal(19,2) (worked out when the list is saved, and again at submit), `Note` (for example *Reduced to the current balance*), `Status` (`PENDING`, `POSTED`, `SKIPPED`, `REVERSED`), `SkipReason` nvarchar(200) (for example *Paid off since the list was saved*), `PaymentId` int FK (the forgiveness payment, once posted). The job posts **these rows**, never a new query. It posts the planned amount, or less if the loan now owes less (a row that can no longer be posted is skipped with a reason). It is safe to rerun: a row already `POSTED` is not posted again.

### LoanIrsReport (new, what was reported for the year, R-125)
`LoanIrsReportId`, `LoanId`, `TaxYear` (smallint), `Kind` (`ORIGINAL`, `CORRECTION`), `Amount` decimal(19,2) (the **total** for the year, not the difference; 0 voids the form), `ReportedDate`, `Reference`. Append-only. The year-end run compares the year's forgiveness-flagged payments (less those reversed) with the last row for the loan and year, and writes a correction when they differ. The exact IRS file is Q-128.

### Posting, reversal and the job
- A **manual** forgiveness is a payment posted with a forgiveness code (Payments page, same checks as any payment: a fixed amount is from $0.01 to the current balance, a percentage is of `OriginalPrincipalAmount`, never more than what is owed). Its reason is `FORGIVEN`; the timeline gets `FORGIVEN`. **✅ Built 2026-12-01 (user chose "option 2"): a manual forgiveness follows the loan program's method.** `NONE`: refused ("this program doesn't forgive loans"). `FIXED`: any amount up to what is owed. `PERCENT`: up to what is owed and never more than the original amount (the percentage itself isn't stored on the program, only on a batch, so staff choose the amount). `SERVICE`: allowed, with a **required reason** (typed on the Payments page) that goes on the loan's timeline event, until the months-of-service feature (`ServiceCreditEntry`) replaces it. A batch is not affected: it checks its own plan.
- **The nightly job** `Sls.Jobs.Forgiveness` (✅ built 2026-11-30, daily at 00:55: after the late fees are charged, before the bills and the ACH files) posts every `SUBMITTED` or `POSTING` batch. For each pending row it works the loan's current balance out again and applies the same rule as when the list was saved; a loan that no longer qualifies is marked `SKIPPED` with "Changed since the batch was submitted: ...". Otherwise it posts **one payment** with the program's `ForgivenessPaymentCode` (source Other, effective today, standard order: late fees, interest, principal), and **the payment and the row (`POSTED`, with its `PaymentId`) are saved in one transaction**, so a rerun or a crash never forgives a loan twice. A loan that can't be posted stays `PENDING` with a note and is tried again; the job exits 1. When no row is pending the batch becomes `POSTED` with its real count and total. A program with no active forgiveness payment code, or whose method changed since the batch was submitted, posts nothing and is reported. It does nothing, and logs nothing, when no batch is waiting. Options `--as-of` and `--dry-run`.
- **A forgiveness payment** is **non-cash** (R-73): the payment carries `IsForgiveness`, copied from its code when posted; its journal row is `FORGIVE` (and `FORGIVEREV` when reversed), which the cash / non-cash report lists on the non-cash side. It is **not a payment by the borrower**: it doesn't set the loan's date last paid, doesn't count as a payment received on the next bill, and the code doesn't move the due date (a forgiveness code can't have *Moves due date* ticked).
- **Reversal** (✅ built 2026-11-30, R-124): a forgiveness payment is reversed with the payment reversal that already exists (R-73): it stays in the history, marked reversed (`IsReversed`, reason *Posted by mistake* or *Other*), the loan's balances and any later payments are recalculated, and the journal gets a **`FORGIVEREV`** row (non-cash). A loan forgiven to zero (paid off by it) is active again. The loan's timeline gets *Forgiveness reversed* (and *Forgiven* when it is posted). A reason is required.
  - **From a batch**: **Reverse** on a loan's row, or **Reverse the whole batch** (every loan still forgiven, one at a time, each in its own transaction; a loan that can't be reversed is reported and stays forgiven, and the batch can be reversed again). The row becomes `REVERSED` in the same transaction; the batch becomes `REVERSED` (with `ReversedByUserId`, `ReversedAtUtc`, `ReversalReason`) once no row is still forgiven. Needs **Forgiveness Batch › Reversed At Utc = U** and nothing else.
  - **A forgiveness posted by hand** is reversed on the Payments page and needs that permission **and** Payment › Is Reversed = U. A payment that belongs to a batch can't be reversed there: it says to use the batch, so the batch shows it.
  - **Year-end reporting** (R-125, not built): a reversed forgiveness is left out of the year's forgiveness total, so a later run recomputes the total and writes a correction; nothing more is needed here.
- **Permissions** (built): **Forgiveness Batch › Add new records** saves a list from the query (its rows are written for the person), **Forgiveness Batch › Status = U** submits or discards a saved batch; both are logged with the user and time. A batch row is left out when the loan is paid off or closed, owes nothing, owes less than a fixed amount, or is already on a submitted or posting batch; a percentage is cut to the balance. Each loan is checked again when the batch is submitted. **Forgiveness Batch › Reversed At Utc = U** reverses a forgiveness (R-124).

### Pages (R-121, R-123)
- **Forgiveness Query** (✅ built 2026-11-30, Servicing menu): the filters and columns of R-121 and **Export to CSV** and **Save as a batch** (✅ built 2026-11-30: with one loan type chosen, the amount or percentage and a reason). *Current balance* is principal + unpaid interest to the cent (never below 0) + fees owed, as the nightly job last worked them out.
- **Forgiveness Batches**: the saved and submitted batches, the preview, **Submit**, each batch's loans and what happened to them, **Reverse**.
- Each gets its Help guide, and passes the accessibility scan (R-99).

## Service-obligation forgiveness ⚠ (R-100 – R-108, proposed 2026-11-20, Q-153 – Q-160)

**Not built.** Every column below is a proposal. It is the first use of the forgiveness payment (R-73) and of grace as a deferment (R-89).

**Decided 2026-12-01 (user): the service is not only teaching** (it may be medical service or another kind), and **the months of service are recorded by hand**. So: the program keeps the **name of its service** (`ServiceKindName`, below), the method is called *Service obligation*, and the months credited are changed only by a **manual entry** (`ServiceCreditEntry`, below). The employment periods and the teaching-only columns (critical-needs years, EPP status, the percent of the school year) are **optional per program** and describe the teaching fellowship.

**How a fellowship moves through Pegasus (proposed):**
1. **Loaded** when the award is made, as a loan at the program's **0% rate**, in the deferred status (R-76) with **no terms and no disclosure**, so the service can be tracked from the first day. Its amount is the award (✅ Q-153a, answered 2026-11-20: loaded at the award).
2. A university reports the **EPP status** (R-105). **Completed**: a 12-month grace begins, the **Completed letter** goes out, and the student is expected to **start teaching**. **Not completed**: the loan is **converted now**, a 6-month grace begins, the **Not completed letter** goes out.
3. **Employment** periods are recorded and **verified**. Each verified period **credits service** (R-102) and posts a **Forgiveness** payment for its share.
4. **Service met** (credited months ≥ required months): the rest is forgiven, status `FORGIVEN`, nothing owed.
5. **Service not met** (✅ Q-154, answered in principle 2026-11-20: **the rules and who decides differ by client and are set by that client's state**, so the deadlines below are **settings on the loan program**, not code, and conversion is a staff action unless the program is set to convert by itself): the loan is **converted**. What is left (the awards less the service credit) is owed, at 0%, over up to **120 payments plus deferments**, and repayment starts when the grace ends, through the **existing deferment job** (terms made on the trigger date, disclosure, Q-159).
6. A borrower **in repayment who starts teaching** has the loan **stopped** (R-103): bills, late fees, delinquency and payment letters pause. When the service is completed, the balance is forgiven and **the payments made are refunded** (Q-156).

### LoanProgram (added columns)
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `ServiceObligationEnabled` | bit | ✔ | Default 0. Off = none of this applies to the program's loans |
| `ServiceKindName` | varchar(40) | | ✅ (2026-12-01) What this program calls its service, shown on screens and letters: `Teaching`, `Medical service`, and so on. Never used by a rule |
| `TrackEmployment` | bit | ✔ | ✅ (2026-12-01) Default 0. On = the loan's Service tab also keeps employment periods (`ServiceEmployment`). Off = only the months are kept. The teaching fellowship turns it on |
| `CriticalNeedServiceYears` | tinyint | | Years owed when teaching in a critical-needs district (3 here). Empty = no such rule |
| `GraceMonthsEppCompleted` | tinyint | | 12 here |
| `GraceMonthsEppNotCompleted` | tinyint | | 6 here |
| `EppCompletedLetterTemplateCode` | varchar(20) FK | | → CorrespondenceTemplate (letter, channel `L`). The **Completed** letter (R-106). Empty = none is sent, and the update is recorded as "no letter" |
| `EppNotCompletedLetterTemplateCode` | varchar(20) FK | | The **Not completed** letter |
| `EmploymentFormTemplateCode` | varchar(20) FK | | The **Employment Verification form** (a fillable PDF, as R-96); printed with the Completed letter |

The program's rate is **0** (a rate of 0 must work in the interest calculation, with no interest rows made) and its maximum number of payments is **120**; neither is new.

### ServiceObligationRule (new, control table)
One row per program and years of funding: `LoanProgramId`, `FundingYears` (tinyint, 1–?), `ServiceYears` (tinyint). Unique on both. For the sample program: 1→3, 2→4, 3→5. Edited on the Loan Programs page, as the late schedule is.

### LoanServiceObligation (new, one per loan with a service duty)
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `LoanServiceObligationId` | int identity PK | ✔ | |
| `LoanId` | int FK, unique | ✔ | |
| `FundingYears` | tinyint | ✔ | Years of funding the student received. ✅ (Q-153c, 2026-11-20) **Counted from the awards**: the number of different academic years among the loan's award disbursements (each award is sent with its **academic year**, a new optional field on the load, e.g. `2026-2027`). Staff can **correct** it with a recorded reason. Recalculated as each award arrives, and `ServiceYearsRequired` with it, until the last funded year |
| `FundingYearsCorrected` | bit | ✔ | Default 0. Set when staff typed the number: the count then stops following the awards until staff clear it |
| `ServiceYearsRequired` | decimal(5,2) | ✔ | From the rule, or the critical-needs years; **kept**, so a later rule change doesn't change a student's duty |
| `RequiredBasis` | char(1) | ✔ | `F` funding table, `C` critical-needs district |
| `EppStatus` | varchar(12) | ✔ | `INPROGRESS`, `COMPLETED`, `NOTCOMPLETED` |
| `EppStatusDate` | date | | The day the university reported it |
| `Status` | varchar(12) | ✔ | `PENDING` (before service), `SERVING`, `STOPPED` (R-103), `MET`, `CONVERTED` |
| `ConvertedDate` | date | | When the award became a loan |
| `ServiceMonthsCredited` | decimal(6,2) | ✔ | Default 0. ✅ (2026-12-01) **The sum of the manual `ServiceCreditEntry` rows**, never calculated from employment: staff type the months. (Verified employment periods can suggest a number, but staff still enter it) |
| `OriginalAwardAmount` | decimal(19,2) | ✔ | The awards the loan stands for, before any service credit |

### ServiceCreditEntry (new, append-only) ✅ decided 2026-12-01
The **manual update of the months of service**. One row per change: `ServiceCreditEntryId`, `LoanId`, `MonthsChange` (decimal(5,2), **plus to add months, minus to correct**), `EffectiveDate` (the date the service ran to), `Note` (required: what the staff member saw, for example "verification form received 11/14"), plus the usual created-by and created-at stamps. Rows are **never edited or deleted**: a mistake is corrected by a new row with the opposite sign. The total on `LoanServiceObligation.ServiceMonthsCredited` follows the rows. Its own **field permission** (so who may enter months is granted, apart from who may view the loan), and a `SERVICE_CREDITED` **timeline event**. Whether a row also posts a forgiveness payment is Q-155g.

### ServiceEmployment (new, append-only except verification; **optional**, used only where the program's `TrackEmployment` is on)
`ServiceEmploymentId`, `LoanId`, `EmployerName`, `SchoolOrDistrict`, `EmployerType` (`PUBLIC`, `NONPUBLIC`, `PUBLICPRE`, `NONPUBLICPRE`), `CriticalNeedDistrict` (bit), `SchoolAddress`, `SchoolPhone`, `PositionHeld`, `StartDate`, `EndDate` (empty while teaching), `PercentOfSchoolYear` (tinyint: **0, 25, 50, 75 or 100**, as the form's boxes; ✅ added 2026-11-20 from the sample form), `FmlaLeaveUsed` (bit), `FmlaLeaveFrom` and `FmlaLeaveTo` (dates, when leave was used; what it does to the credit is Q-161), `VerifiedDate` (the day the Employment Verification form was received and accepted; **only verified periods earn credit**), `MonthsCredited` (decimal(5,2), set at verification; proposed: the months from `StartDate` to `EndDate` × `PercentOfSchoolYear`, Q-155c), `Notes`. A period can be **corrected** only before verification; a verification can be **reversed** (its forgiveness reversed with it, as R-73 allows).

### Posting
- **Forgiveness payment**: a payment code `FORGIVE` (application method principal only, **no cash**, does not move the due date), reason `SERVICE`, amount **= the award × months credited by this period ÷ months required** (proposed, Q-155a; rounded to the cent, the last period takes the remainder so the total is exact). Appears in the journal and in the **non-cash** side of the cash / non-cash report; the end-of-day check covers it (R-73).
- **Conversion** is a **status change**, not a money movement when the loan was loaded at the award (Q-153a). If instead the loan is created at conversion, the load carries the awards and the service already credited.
- **Refund** (R-103): a `REFUND` journal type (cash **out**) and a `LoanRefund` row (`LoanRefundId`, `LoanId`, `Amount` decimal(19,2), `DueDate`, `PaidDate`, `Reference`, `Reason`). Pegasus **works out and records what is owed back**: all payments made, or only the part forgiven, by the program's `RefundBasis`; fees only when `RefundFees` is set (✅ Q-156c, 2026-11-30). **Paying it happens outside Pegasus**: staff click **Record refund paid** with a reference (a check number); no accounts-payable file and no ACH credit for now (✅ Q-156d). A refund is **not a reversal**. Refunds are never deleted, only voided with a reason.
- **Stop** (R-103, ✅ Q-156): `LoanServiceObligation` also keeps `StoppedDate`, `TeachingStartDate` (typed from the verification form), `StoppedByUserId` and `StopNote`. While stopped: no bills, late fees, delinquency, calls or payment letters, and no interest (for a rate above 0%). If the service is not completed, the stop ends and payments restart, the months stopped **skipped** (the due date moves to after the stop). If the program's `StopPausesTerm` is on (default), the term's end date moves out by the length of the stop.

### Letters and the update (R-105, R-106)
- An **EPP update** is a row in a new `EppStatusUpdate` (`LoanId`, `Status`, `ReportedDate`, `Source`, `ReportedBy`, `LetterGeneratedLetterId`), **append-only**. Saving one sets `EppStatus` and, in the same save, queues the program's matching letter for the nightly letter run (the repayment-disclosure mechanism, 6f), so a letter goes out **once per update** and a **correction** is a new update (Q-158d).
- The letters use the **GeneratedLetter** table and PDF filler (docs: CorrespondenceTemplate). New merge fields: grace months, grace end date, amount converted, service credited, service still owed, the loan's term and payment (after the terms are made).
- The **repayment disclosure** (R-37) is **not sent when the loan loads** for a program with a service duty. Whether it is sent when repayment starts is Q-159.

### Pages and permissions (built 2026-11-20: ACH Files, ACH Exceptions and ACH Return Rules; the details are in docs/05)
- **Loan Programs**: a **Service obligation** section (the table, the grace months, the three templates).
- **Loans**: a **Service** tab: the duty, the years credited, the employment periods and their verification, the EPP updates, the stop button and the refund due. Buttons: **Record EPP status**, **Add employment**, **Verify employment**, **Convert to loan**, **Stop loan for service**, **Record refund paid**.
- **Service Obligations** report (R-104), with PDF and CSV like the other reports (docs/09).
- Field permissions in the catalog: Loan Service Obligation (all fields), Service Employment (Verified Date apart, so the person who enters a job isn't always the one who verifies), Loan Refund. **Verify**, **Convert**, **Stop** and **Refund** each get their own permission.
- Timeline events: `EPP_REPORTED`, `SERVICE_VERIFIED`, `SERVICE_CONVERTED`, `SERVICE_STOPPED`, `SERVICE_MET`, `REFUND_DUE`, `REFUND_PAID`, and `FORGIVEN` (already in the list).

### Worked example (proposed formula, to confirm)
**In months (2026-12-01):** the same example, with months typed by staff: 4 years owed = **48 months** required. Staff enter **12** months after the verification arrives, so 12 ÷ 48 = 25% of the $20,000 = **$5,000** forgiven. A medical-service program works the same way with its own months required and its own `ServiceKindName`.

Awards of **$10,000 for each of 2 years** = **$20,000**; 2 years of funding = **4 years of service owed**. The student completes the EPP, teaches **1 year** (not critical-needs), then stops teaching. Credit = 1 ÷ 4 = 25% = **$5,000 forgiven** by the one verified period. The loan converts at **$15,000, 0%, 120 payments of $125.00**, repayment beginning after the 12-month grace. If the student teaches **in a critical-needs district**, the duty is **3 years**, so the same year is worth 1 ÷ 3 = $6,666.67 forgiven and $13,333.33 owed.

## JobRun and the status light ✅ (R-126 – R-131, decided 2026-12-01, Q-168; built)

One row per scheduled run of a job, written by `deploy\run-job.ps1` (not by the .NET job programs, so a run that never started is recorded too). It replaces the flat files in `logs\`.

| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `JobRunId` | int identity PK | ✔ | |
| `JobName` | varchar(20) | ✔ | `Accrual`, `Delinquency`, `Deferment`, `EndOfDay`, `Billing`, `Ach`, `AchReturns`, `Letters`, `Forgiveness` |
| `Target` | varchar(4) | ✔ | `Test` (UAT) or `Dev` |
| `SiteId` | varchar(30) | | From `site-id.txt` |
| `MachineName` | varchar(60) | ✔ | |
| `StartedAtUtc`, `EndedAtUtc` | datetime2 | ✔ | |
| `ExitCode` | int | ✔ | 0 fine, 1 needs a person, 2 bad arguments or setup, 91 begin hook failed, 92 end hook failed |
| `Severity` | varchar(7) | ✔ | `OK` (0), `WARNING` (1), `ERROR` (anything else) |
| `IsQuiet` | bit | ✔ | The job had nothing to do (exit 0, "Nothing to do", no hook output). No output is kept; deleted after 7 days |
| `Summary` | nvarchar(300) | ✔ | The first line the job printed, or why it failed |
| `Output` | nvarchar(max) | | What the job printed (cut at 500,000 characters, with a note) |
| `HookOutput` | nvarchar(max) | | What the site hooks printed, and that a hook failed |
| `ReviewedAtUtc`, `ReviewedByUserId`, `ReviewNote` | datetime2, int FK, nvarchar(500) | | Set by **Mark reviewed** (Warning and Error runs only). The note is required |
| standard columns | | ✔ | The wrapper writes them as SYSTEM (user 1) |

- **Retention:** the wrapper deletes quiet rows older than 7 days and every row older than 13 months, after each run. Needs only the jobs account's existing db_datawriter.
- **Fallback:** if the insert fails the wrapper writes the old flat file (`logs\<job>-<yyyy-MM>.log`) with a note saying why.
- **Permissions** (`Job Runs` page, entity `JobRun`, system-maintained): any field at **I** opens the page and shows the light; **Reviewed At Utc = U** marks runs reviewed.
- **The light** is worked out by `JobRunService.StatusAsync`: **Error** if any unreviewed run is an Error; else **Warning** if any run is an unreviewed Warning, or a job that has run before is late (its latest run, quiet or not, is older than its expected gap: 26 hours, or 1 hour for `EndOfDay` and `AchReturns`); else **OK**. A job never recorded is not expected. It shows the counts and names the late jobs.

## JobSchedule and the heartbeat ✅ (R-132 – R-138, decided 2026-12-01, Q-169; built)

### JobSchedule (control table, one row per job)
| Column | Type | Required | Notes |
|--------|------|----------|-------|
| `JobName` | varchar(20) PK | ✔ | The same names as `JobRun` |
| `IsEnabled` | bit | ✔ | Off = the heartbeat never starts it by itself (Run now still works) |
| `ScheduleType` | varchar(8) | ✔ | `DAILY` or `INTERVAL` |
| `TimeOfDay` | time(0) | | `DAILY`: the time in the business time zone |
| `IntervalMinutes` | int | | `INTERVAL`: 5 to 1440, counted from midnight in the business time zone |
| `NextDueUtc` | datetime2 | | Worked out when the row is saved, enabled or started; empty = the heartbeat works it out |
| `RunningSinceUtc` | datetime2 | | Set when a run is claimed, cleared when the launcher finishes; a mark older than 3 hours is stale and ignored |
| `LastStartedAtUtc` | datetime2 | | |
| `RunRequestedAtUtc`, `RunRequestedByUserId` | datetime2, int FK | | **Run now**: the next heartbeat starts the job and clears these |
| standard columns | | ✔ | |

Seeded by the heartbeat, not by a migration, from the table below (a job added later gets its row the same way); a job already in the table is never changed by it.

| Job | Default | Why then |
|-----|---------|----------|
| Accrual | daily 00:15 | first: interest through yesterday |
| Delinquency | daily 00:45 | after interest; charges late fees |
| Deferment | daily 00:50 | after interest |
| Forgiveness | daily 00:55 | after late fees; before bills and ACH |
| Billing | daily 01:00 | after forgiveness |
| Ach | daily 01:20 | after bills |
| Letters | daily 01:30 | after the others |
| EndOfDay | every 15 minutes | |
| AchReturns | every 15 minutes | |

### JobSchedulerStatus (one row, not audited)
`Id` (always 1), `LastTickAtUtc`, `LastTickMachine`: written by every heartbeat (a direct update, so the change history isn't flooded). The status light uses it (R-137).

### The heartbeat (`Sls.Jobs.Run tick`, every minute)
1. Writes `LastTickAtUtc`; adds any missing job rows from the defaults.
2. For each **enabled** job (and any with a **Run now** request): a row with no `NextDueUtc` gets one and waits for it. A job due by its schedule that is **more than 4 hours late** is **skipped** (a Warning is recorded on Job Runs) and its next time is worked out. A job still **running** is skipped (a Run now request waits).
3. Otherwise it **claims** the job with one conditional update (the row's version must still match, so two heartbeats can't both start it): `RunningSinceUtc` and `LastStartedAtUtc` are set, the next time is worked out from now, and any Run now request is cleared.
4. It then **starts** the job through the launcher: a child process today (`IJobStarter`; the heartbeat waits for the jobs it started, and its task allows several heartbeats at once); in AWS an ECS task per due job.
Times: a `DAILY` time that falls in the gap when the clocks go forward runs at the first valid moment after it; one that happens twice runs once (the first). Interval slots are counted from local midnight.

### The launcher (`Sls.Jobs.Run <Job> [--scheduled] [--target Test|Dev]`)
Does what `run-job.ps1` did, so the behaviour and the exit codes (91 begin hook failed, 92 end hook failed) are unchanged: sets the Dev folders and database for `--target Dev`, finds the key ring certificate, runs the site hooks (Windows only; `<Job>.<SiteId>.begin.ps1` / `.end.ps1`), runs the job program with `--environment Test` (and stops it after 2 hours), records the `JobRun` (with the flat file as fallback), and, for a scheduled start, clears `RunningSinceUtc`. If the job program can't be started the run is an Error (exit code 2).

## Relationship summary

```
Lender 1──* LoanProgram 1──* LoanProgramDelinquencyStep
  │  │            │                    │
  │  │            1                    │
  │  └──────1──*  Loan  *──1 VariableRateSchedule 1──* VariableRateEntry
  │               │
  │   ┌───────────┼──────────────┬──────────────────┬───────────────────────┐
  │   *           *              *                  *                       *
  │ LoanParty  PaymentTerm    Payment   LoanDelinquencyAction   LoanCreditReportHistory
  │   *                                                                     *
  │   1                                                                     1
  │ Person 1──* PersonAddress                                               │
  │        1──* PersonPhone                                                 │
  │        1──* PersonNote *──0..1 Loan                                     │
  └──────────────────────────────────1──*  Metro2File  1──*─────────────────┘
```

Billing groups (Q-96): `Person 1──* BillingGroup *──1 Lender`, `BillingGroup 1──* Loan` (optional on the
loan), `BillingGroup 1──* GroupPayment 1──* Payment` (optional on the payment).

Monthly bills (Q-97): `Person 1──* BillingStatement 1──* BillingStatementLoan *──1 Loan`,
`BillingStatement *──0..1 BillingGroup`, `Lender 1──* BillMessage`, `Lender *──0..1 CorrespondenceTemplate`
(the bill template).
