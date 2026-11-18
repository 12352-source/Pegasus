-- Help bubble text for the website's fields (Q-67; docs/02-data-model.md, "FieldHelp").
--
-- This file is the master copy. Running it makes the FieldHelp table match it exactly: new rows are added,
-- changed text is updated, and rows no longer listed here are removed. It's safe to run again.
--
--   sqlcmd -S helmsdev02 -d ScholarshipLoanServicing -E -I -i db/field-help.sql
--
-- EntityName and FieldName are the names on the Users page permission grid's rows, without spaces
-- (e.g. "Loan Program" > "On Time Payment Percent" is LoanProgram, OnTimePaymentPercent). Help text is plain
-- text, at most 1000 characters. Write an apostrophe as two: 'can''t'. The site shows changes after a page
-- reload, within 5 minutes.
--
-- Each entry says what the field is, then what's checked when you save ("edits"), including checks against
-- other fields ("cross edits"). If you change a rule in the code, change its text here too.
--
-- DRAFT 2026-11-03: written from the docs/ specs and the save checks in the code. To be reviewed by the business.

SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

MERGE dbo.FieldHelp AS t
USING (VALUES
    -- People page: details
    ('Person', 'FirstName', N'The person''s first name. Required, up to 50 characters.'),
    ('Person', 'MiddleInitial', N'One letter. Optional.'),
    ('Person', 'LastName', N'The person''s last name. Required, up to 50 characters.'),
    ('Person', 'GenerationCode', N'Jr, Sr and so on, as one character: J for Jr, S for Sr, 2 to 9 for II to IX. Optional. Credit reporting sends it, and it helps the bureaus match the right person.'),
    ('Person', 'DateOfBirth', N'Optional. Can''t be in the future.'),
    ('Person', 'Email', N'Used for emailed letters and notices. Optional, up to 254 characters. Must look like an email address: name@example.com, with no spaces.'),
    ('Person', 'Ssn', N'9 digits; dashes are allowed and removed. Stored encrypted and shown masked; Reveal shows it in full and is recorded in the history. Two people can''t have the same SSN: if another account already has it, the save is refused and that account number is shown.'),
    ('Person', 'DriverLicenseNumber', N'Up to 30 characters. Stored encrypted and shown masked. If there''s a license number, License state is required too.'),
    ('Person', 'DriverLicenseState', N'The state that issued the driver license: 2 capital letters, for example TX. Required when there''s a license number.'),

    ('Person', 'IdentityTheftStatus', N'Whether this person says they''re a victim of identity theft. Claimed: being investigated. Confirmed: upheld. Not upheld: investigated and rejected. While claimed or confirmed, the loans ticked on the Loans tab get no late emails, letters, calls or late fees for this person, and credit reporting treats them as disputed (claimed) or removes the person (confirmed). Who decided is recorded when you save Confirmed or Not upheld.'),
    ('Person', 'IdentityTheftClaimedDate', N'The date the person reported the identity theft. Required unless the status is None; can''t be in the future.'),
    ('Person', 'IdentityTheftDecidedDate', N'The date the claim was confirmed or not upheld. Required for those two; blank while it''s still being investigated. Can''t be before the claimed date or in the future.'),
    ('LoanParty', 'IdentityTheftAffected', N'Tick each loan the identity theft claim covers. A victim may also have a genuine loan, so only the ticked loans are affected, and only while the claim is Claimed or Confirmed.'),

    -- People page: addresses
    ('PersonAddress', 'AddressType', N'Mailing, Permanent or Other.'),
    ('PersonAddress', 'AddressLine1', N'Usually the street address. Required, up to 100 characters.'),
    ('PersonAddress', 'AddressLine2', N'For example an apartment or suite. Optional, up to 100 characters.'),
    ('PersonAddress', 'AddressLine3', N'Mostly needed for addresses outside the US. Optional, up to 100 characters.'),
    ('PersonAddress', 'City', N'City, town or locality. Required, up to 60 characters.'),
    ('PersonAddress', 'StateProvince', N'When the country is US: required, and must be a 2-letter US state code, for example TX. Other countries: the province, region or county, if any (optional, up to 60 characters).'),
    ('PersonAddress', 'PostalCode', N'When the country is US: required, as a ZIP code 12345 or 12345-6789. Other countries: optional, as written there, up to 20 characters.'),
    ('PersonAddress', 'CountryCode', N'2 capital letters, for example US, CA or MX. US addresses must also have a US state and a ZIP code.'),
    ('PersonAddress', 'ReturnedMailCode', N'None, Returned (mail came back) or Bad (known to be wrong). Set it when mail to this address comes back.'),
    ('PersonAddress', 'ReturnedMailDate', N'The date the mail came back. Optional.'),
    ('PersonAddress', 'IsPrimary', N'The person''s main address. A person has one primary address: marking this one primary unmarks the others when you save.'),

    -- People page: phones
    ('PersonPhone', 'PhoneNumber', N'In international form: + then the country code and number, 8 to 15 digits, no spaces or dashes. A US number looks like +15125550100.'),
    ('PersonPhone', 'PhoneType', N'Mobile, Home or Work.'),
    ('PersonPhone', 'IsPrimary', N'The number to call first. A person has one primary phone: marking this one primary unmarks the others when you save.'),

    -- People page: notes
    ('PersonNote', 'NoteText', N'Anything worth remembering about this person, such as what was said on a call. Required, up to 4,000 characters. Notes are permanent: they can''t be changed or deleted, so to correct one, add a new note. Don''t type full SSNs, license or bank account numbers into a note.'),
    ('PersonNote', 'LoanId', N'Optional. Choose one of this person''s loans if the note is about it; the note then also shows on that loan''s Notes tab.'),

    -- Lenders page
    ('Lender', 'LenderCode', N'The lender''s short code. Required, up to 10 characters, no spaces, and no two lenders can share it. Loan files from the originating system use it to say which lender a loan belongs to, so it can''t be changed once the lender is added.'),
    ('Lender', 'LenderName', N'The lender''s full name. Required, up to 100 characters. Credit reporting uses it as the reporter name unless Reporter name is filled in.'),
    ('Lender', 'AddressLine1', N'First line of the lender''s address, usually the street. Up to 100 characters. Credit reporting uses this address unless Reporter address is filled in.'),
    ('Lender', 'AddressLine2', N'Second address line, for example a suite or floor. Optional, up to 100 characters.'),
    ('Lender', 'AddressLine3', N'Third address line. Mostly needed for addresses outside the US. Optional, up to 100 characters.'),
    ('Lender', 'City', N'City, town or locality of the lender''s address. Up to 60 characters.'),
    ('Lender', 'StateProvince', N'For a US address, the 2-letter state code, for example TX. Outside the US, the province, region or county, if there is one. Up to 60 characters.'),
    ('Lender', 'PostalCode', N'For a US address, the ZIP code: 12345 or 12345-6789. Outside the US, the postal code as it''s written there. Up to 20 characters.'),
    ('Lender', 'CountryCode', N'Required: 2 capital letters, for example US, CA or MX.'),
    ('Lender', 'StaffContactPhone', N'The number servicing staff call to reach the lender''s own staff. Not for borrowers. Optional, up to 20 characters.'),
    ('Lender', 'BorrowerCallCenterPhone', N'The number borrowers call with questions about their loans. Optional, up to 20 characters.'),
    ('Lender', 'AchRoutingNumber', N'The 9-digit ABA routing number of the lender''s bank for ACH. Optional, but if it''s filled in it must be a valid routing number: the last digit is a check digit, so most typing mistakes are caught when you save.'),
    ('Lender', 'AchAccountNumber', N'The lender''s bank account number for ACH, at the routing number above: 4 to 17 digits. It''s stored encrypted and shown masked. Reveal shows it in full and is recorded in the history.'),
    ('Lender', 'AchRateDiscount', N'How much a borrower''s interest rate drops while they pay by ACH, in percentage points: 0.25 turns 5.125% into 4.875%. 0 means no discount; it can''t be negative. It comes off when the borrower signs up for ACH and goes back on when they leave. Changing it doesn''t affect borrowers already on ACH.'),
    ('Lender', 'Metro2EquifaxProgramId', N'The program ID Equifax gave this lender for credit reporting, up to 10 characters. If any of the lender''s programs report, at least one bureau''s program ID is required.'),
    ('Lender', 'Metro2ExperianProgramId', N'The program ID Experian gave this lender for credit reporting, up to 5 characters. If any of the lender''s programs report, at least one bureau''s program ID is required.'),
    ('Lender', 'Metro2TransUnionProgramId', N'The program ID TransUnion gave this lender for credit reporting, up to 10 characters. If any of the lender''s programs report, at least one bureau''s program ID is required.'),
    ('Lender', 'Metro2InnovisProgramId', N'The program ID Innovis gave this lender for credit reporting, up to 10 characters. If any of the lender''s programs report, at least one bureau''s program ID is required.'),
    ('Lender', 'Metro2ReporterName', N'The name sent at the top of the credit reporting file, up to 40 characters. Leave it blank to use the lender''s name.'),
    ('Lender', 'Metro2ReporterAddress', N'The address sent at the top of the credit reporting file, on one line, up to 96 characters. Leave it blank to use the lender''s address.'),
    ('Lender', 'Metro2ReporterPhone', N'The phone number sent at the top of the credit reporting file: exactly 10 digits, no dashes or spaces. Required if any of the lender''s programs report to the credit bureaus.'),
    ('Lender', 'Metro2IdentificationNumber', N'The lender''s ID with the credit bureaus (the furnisher ID), up to 20 characters. It''s printed on every account in the credit reporting file. Required if any of the lender''s programs report.'),
    ('Lender', 'Metro2ProgramDate', N'The date the lender started reporting to the credit bureaus. Required if any of the lender''s programs report.'),
    ('Lender', 'Metro2ProgramRevisionDate', N'The date the lender''s credit reporting was last changed. Optional. Can''t be before the program date.'),

    -- Lenders page: NACHA tab (all but discretionary data are needed before the lender's first ACH file)
    ('Lender', 'AchImmediateDestination', N'The routing number of the bank that receives the ACH file: 9 digits, with a check digit, so most typing mistakes are caught. Goes in the file header.'),
    ('Lender', 'AchImmediateDestinationName', N'The receiving bank''s name, up to 23 characters, as the bank asks for it. Letters are saved as capitals; only letters, digits, spaces and & - . , / ( ) '' are allowed.'),
    ('Lender', 'AchImmediateOrigin', N'The ID the bank gave you for sending files, up to 10 characters, exactly as the bank gives it: often 9 digits, or 1 followed by a tax ID. Shorter values get leading spaces in the file.'),
    ('Lender', 'AchImmediateOriginName', N'The sender''s name in the file header, up to 23 characters. Letters are saved as capitals; only letters, digits, spaces and & - . , / ( ) '' are allowed.'),
    ('Lender', 'AchOriginatingDfiId', N'Exactly 8 digits: usually the first 8 digits of the immediate destination routing number (the bank sending the debits for you). Goes in each batch header.'),
    ('Lender', 'AchCompanyName', N'The company name borrowers see on their bank statement, up to 16 characters (NACHA''s limit). Letters are saved as capitals.'),
    ('Lender', 'AchCompanyId', N'The company ID the bank gave you, up to 10 characters, often 1 followed by a tax ID.'),
    ('Lender', 'AchCompanyEntryDescription', N'What the debit is for, shown on the borrower''s bank statement: up to 10 characters, for example LOAN PYMT.'),
    ('Lender', 'AchCompanyDiscretionaryData', N'Optional, up to 20 characters, for your bank''s or your own use. Most lenders leave it blank.'),
    ('Lender', 'AchServiceClassCode', N'What the batches hold: 225 debits only (usual for collecting payments), 200 mixed debits and credits, or 220 credits only. A balanced file must use 200, because it adds a credit.'),
    ('Lender', 'AchStandardEntryClass', N'How borrowers authorized the debits: PPD for a signed form, WEB for online, TEL by phone. It must match how authorization really happened (NACHA rule).'),
    ('Lender', 'AchBalancedFile', N'Tick this if the bank wants each file to balance: the system adds a credit to the lender''s own ACH account for the total of the debits. Needs service class 200 and the lender''s ACH routing and account numbers on the Details tab.'),
    ('Lender', 'AchSendPrenotes', N'Tick this to send a $0 test entry (a prenote) for a borrower''s bank account before the first real debit, so a wrong account is caught before money moves.'),
    ('Lender', 'AchPrenoteWaitDays', N'How many banking days to wait after a prenote before the first real debit: 3 to 30. NACHA requires at least 3.'),

    -- Loan Programs page
    ('LoanProgram', 'LoanTypeCode', N'A short code for this kind of loan, for example DEMOFIX. Required, up to 10 characters, no spaces, and no two programs can share it. Loan files from the originating system use it to say which program a loan is under, so it can''t be changed once added.'),
    ('LoanProgram', 'LoanProgramName', N'The program''s full name, for staff. Required, up to 100 characters.'),
    ('LoanProgram', 'LenderId', N'The lender that owns this program. Required. Each program belongs to one lender, and that can''t be changed once the program is added. If the program reports to the credit bureaus, the lender must be set up for credit reporting first.'),
    ('LoanProgram', 'MinimumPaymentAmount', N'The smallest scheduled monthly payment a loan under this program can have, in dollars. Can''t be negative. A loan''s payment term can''t be set below it.'),
    ('LoanProgram', 'MaximumRepaymentTermMonths', N'The most monthly payments a loan under this program can be scheduled over. At least 1; for example, 120 is 10 years. A loan''s payment term can''t have more payments than this.'),
    ('LoanProgram', 'RateType', N'Fixed: every loan gets the program''s fixed rate and keeps it; fill in Fixed rate. Variable: loans follow a rate schedule, and each day''s interest is charged at that day''s rate; choose a Rate schedule. A program has one or the other, never both.'),
    ('LoanProgram', 'FixedInterestRate', N'The annual interest rate as a percent: 5.125 means 5.125%. Required for a fixed program. From 0 up to (but not including) 100; 0 is only allowed if Zero rate allowed is ticked. Each loan copies it when it''s loaded and keeps it, so changing it here affects only loans loaded afterwards.'),
    ('LoanProgram', 'VariableRateScheduleId', N'The rate schedule this program''s loans follow. Required for a variable program. A new loan starts at the schedule''s rate on its interest start date; a loan is refused if no schedule entry covers that date. After that, each day''s interest is charged at that day''s rate. Schedules are set up on the Variable Rates page.'),
    ('LoanProgram', 'ZeroRateAllowed', N'Tick this if the program''s rate may be 0%. If it isn''t ticked, a 0% fixed rate can''t be saved, and a loan whose rate would be 0% is refused when it''s loaded.'),
    ('LoanProgram', 'DaysToFirstPayment', N'How many days after a loan''s interest start date its first payment is due. Can''t be negative. If that falls on the 29th, 30th or 31st, the due date moves to the 1st of the next month.'),
    ('LoanProgram', 'AchDebitDaysBeforeDue', N'When borrowers on ACH are debited: 0 means on the due date; a number from 1 to 15 means that many days before it. Changing it affects the next ACH file.'),
    ('LoanProgram', 'LateFeeType', N'How the late fee is worked out: a fixed dollar amount, a percentage of the scheduled payment, or no late fee. With no late fee, the amount must be 0 and the minimum and maximum blank. The fee is charged by the late schedule''s Charge late fee step.'),
    ('LoanProgram', 'LateFeeValue', N'For a fixed fee, the dollar amount, more than 0: 15 means $15.00. For a percentage fee, the percent of the scheduled payment, more than 0 and at most 100: 5 means 5%. With no late fee, leave it at 0. The fee is rounded to the nearest cent.'),
    ('LoanProgram', 'LateFeeMinimum', N'The late fee is never less than this, in dollars. Mainly used with percentage fees. Optional; can''t be negative. Leave it blank when there''s no late fee.'),
    ('LoanProgram', 'LateFeeMaximum', N'The late fee is never more than this, in dollars. Optional; can''t be negative, and can''t be less than the minimum. Leave it blank when there''s no late fee.'),
    ('LoanProgram', 'LateFeeLifetimeMaximum', N'The most late fees this program may ever charge on one loan, in dollars. Optional. When a new fee would go over it, the fee is cut to what is left. Can''t be less than the maximum fee.'),
    ('LoanProgram', 'MinimumPastDueAmount', N'Late emails, calls, letters and late fees start only when more than this is past due, in dollars. 0 means any amount. Can''t be negative.'),
    ('LoanProgram', 'OnTimePaymentPercent', N'How much of the scheduled payment counts as paying a month: more than 0 and at most 100. 90 means a payment of at least 90% of the scheduled amount moves the next due date forward one month. Smaller payments add up until together they reach it.'),
    ('LoanProgram', 'ReportToCreditBureaus', N'Tick this if loans under this program go in the monthly credit reporting (Metro 2) file. Then Metro 2 portfolio type and account type are required, and the lender must already have its credit reporting fields filled in (identification number, reporter phone, program date and at least one bureau program ID).'),
    ('LoanProgram', 'Metro2PortfolioType', N'The Metro 2 portfolio type for these loans, one letter: C, I, M, O or R. I means installment. Required if the program reports to the credit bureaus.'),
    ('LoanProgram', 'Metro2AccountType', N'The Metro 2 account type code for these loans, 2 characters, for example 12 for an education loan. Required if the program reports to the credit bureaus.'),

    -- Loan Programs page: late schedule
    ('LoanProgramDelinquencyStep', 'DaysLate', N'How many days late a loan must be for this step to happen: at least 1, for example 10. A program can''t have the same action twice at the same number of days. Save the program before adding steps.'),
    ('LoanProgramDelinquencyStep', 'ActionCode', N'What happens. Email, letter and late fee steps are done by the system. A staff call step puts the loan in the call queue until someone records how the call went.'),
    ('LoanProgramDelinquencyStep', 'TemplateCode', N'For an email or letter step, which template is sent. The template must exist and match the step: an email step needs an email template and a letter step a letter template. Leave it blank for call and late fee steps. Templates are set up on the Correspondence Templates page.'),
    ('LoanProgramDelinquencyStep', 'IsActive', N'Untick this to stop using the step without deleting it.'),

    -- Variable Rates page
    ('VariableRateSchedule', 'Label', N'A name for the schedule that says what it follows, for example "SOFR 30-day + 2%". Required, up to 50 characters, and no two schedules can share it.'),
    ('VariableRateEntry', 'StartDate', N'The first day this rate applies. Required. Each entry must start the day after the previous one ends: no gaps and no overlaps.'),
    ('VariableRateEntry', 'EndDate', N'The last day this rate applies. Can''t be before the start date. Only the newest entry may be left blank, so its rate carries on; fill it in when you add the next rate.'),
    ('VariableRateEntry', 'Rate', N'The full annual interest rate for these days, as a percent: 5.125 means 5.125%. Can''t be negative. It''s the rate charged, not a margin added to an index.'),

    -- Loans page: details
    ('Loan', 'LoanStatus', N'Active, Paid off or Closed. A loan becomes Paid off by itself when a payment pays it in full, and goes back to Active if that payment is reversed. Only active loans take payments.'),
    ('Loan', 'LoanOpenDate', N'The date the loan was opened. Payments can''t be effective before it.'),
    ('Loan', 'LoanClosedDate', N'The date the loan was paid off or closed. Can''t be before the open date. Set by itself when a payment pays the loan in full.'),
    ('Loan', 'InterestStartDate', N'The first day interest is charged.'),
    ('Loan', 'LateFeeWaived', N'The total of late fees staff have waived on this loan. The late fee balance is charged, less paid, less waived. Set by waiving a fee on the Delinquency tab; it can''t be typed in.'),
    ('LoanLateFeeWaiver', 'IsReversed', N'Yes once a waiver has been undone. The fee is then owed again. Needs Update access to undo a waiver.'),
    ('LoanScraBenefit', 'StartDate', N'When the servicemember''s SCRA benefit starts: the day active duty began. Must be after the loan''s opened date and not in the future. Can''t be changed once added; cancel it and add a new one.'),
    ('LoanScraBenefit', 'EndDate', N'When the benefit ends. Leave empty while it''s still in effect. Not before the start date. A late fee isn''t charged for a missed payment due from the start through the end.'),
    ('LoanScraBenefit', 'RequestedDate', N'The day the servicemember''s written request arrived. Not in the future.'),
    ('DefermentType', 'DefermentTypeCode', N'The code for this kind of deferment, for example INSCHOOL or FORBEAR. Letters, digits, dashes and underscores; saved as capitals. Can''t be changed once added.'),
    ('DefermentType', 'Description', N'What staff see when they pick this type, for example In school or Forbearance.'),
    ('DefermentType', 'RequiresSpecialPermission', N'Ticked: only staff whose Loan Deferment "Is Restricted Type" field is set to U can put a loan into this type. Use it for a type such as forbearance that managers should grant.'),
    ('DefermentType', 'PendingTermsDaysBefore', N'How many days before a deferment of this type ends the nightly run makes the new repayment terms and sends the repayment disclosure and email. 0 means on the day it ends. From 0 to 365.'),
    ('DefermentType', 'IsActive', N'Only active types can be chosen for new deferments. Untick it to retire a type that has been used; old deferments keep it.'),
    ('LoanProgramDefermentType', 'DefermentTypeCode', N'The deferment types a loan of this program may be put into. Tick the ones the program allows, then click Save allowed types.'),
    ('LoanProgram', 'LoadsIntoDefermentTypeCode', N'The deferment type new loans of this program start in, so no payment is due until repayment starts. Choose none to load straight into repayment. It must be one of the types the program allows, and it only affects loans loaded after you save.'),
    ('LoanProgram', 'DefaultDefermentMonths', N'When a loan starts deferred and the sender gives no repayment date, repayment starts this many months after the loan is loaded. From 0 to 240. If it is empty or 0, the sender must give a date.'),
    ('LoanProgram', 'RepaymentNoticeEmailTemplateCode', N'The email template sent to the borrower, with the repayment disclosure, when a deferred loan''s pending repayment terms are made (the number of days before the deferment ends set on its type). Pick an email template from the Email Templates page, or none to send no email.'),
    ('Loan', 'RepaymentTriggerDate', N'On a deferred loan: the day repayment starts. It came with the loan, or is the load date plus the program''s default months. The repayment terms are made ahead of it by the nightly run.'),
    ('Loan', 'RateType', N'Fixed or variable. A variable loan needs a rate schedule; a fixed loan can''t have one.'),
    ('Loan', 'CurrentInterestRate', N'The annual rate charged now, as a percent, after any ACH discount. From 0 up to (but not including) 100; 0 only if the loan''s program allows a zero rate.'),
    ('Loan', 'VariableRateScheduleId', N'The rate schedule a variable loan follows. Required for a variable loan; must be blank for a fixed one.'),

    -- Loans page: ACH
    ('Loan', 'AchRoutingNumber', N'The borrower''s bank routing number: 9 digits, with a check digit, so most typing mistakes are caught. Signing up for ACH takes the lender''s ACH discount off the loan''s rate.'),
    ('Loan', 'AchAccountNumber', N'The borrower''s bank account number: 4 to 17 digits. It''s stored encrypted and shown masked; Reveal shows it in full and is recorded in the history.'),

    -- Payment terms (Loans and Payment Terms pages)
    ('Loan', 'CurrentPaymentTermId', N'The term the loan''s next due date falls in. Set by the system as payments move the due date along the schedule; Replaced terms were taken over by a newer term.'),
    ('PaymentTerm', 'ExpectedPaymentAmount', N'The scheduled monthly payment, in dollars. More than 0, and not less than the program''s minimum payment. The loan''s terms must pay it off; the last payment can be smaller.'),
    ('PaymentTerm', 'NumberOfPayments', N'How many monthly payments the term runs for, unless a later term starts first: then it stops the month before. Every payment on the schedule, the ones already due and the ones to come, can''t be more than the program''s maximum term for the life of the loan.'),
    ('PaymentTerm', 'IsReducedPayment', N'Yes for a step of a reduced-payment plan the borrower asked for. Such a step can be less than the program''s minimum payment, but only for staff given Update access to this field. Every step must still pay at least one month of interest.'),
    ('PaymentTerm', 'EffectiveDate', N'The date this set of terms was agreed. The first payment due date can''t be before it.'),
    ('PaymentTerm', 'FirstPaymentDueDate', N'The first payment due date under this term. Must be on day 1 to 28 of a month, and can''t be before the effective date. A term starting on another day moves the due day. No more than 2 months between the previous term''s last payment and this date. For the term a loan arrives with, it''s the interest start date plus the program''s days to first payment.'),
    ('Payment', 'ApplicationCode', N'Optional. A payment code applies the money to one balance (principal, interest or late fees) and decides whether the payment moves the due date. Blank is the standard way: late fees, then interest, then principal, moving the due date. A single-balance payment can''t be more than that balance.'),
    ('PaymentApplicationCode', 'ApplicationCode', N'The code staff pick when posting a payment. Letters, digits, dashes and underscores. Can''t be changed once added.'),
    ('PaymentApplicationCode', 'ApplicationMethod', N'Where the money goes: the standard order (late fees, interest, principal), or all of it to principal, interest or late fees. Can''t be changed once added; posted payments keep what it was.'),
    ('PaymentApplicationCode', 'AdvancesDueDate', N'Ticked: payments with this code move the next due date by the due date rules. Not ticked: the due date stays where it is (for example an extra payment to principal). Changing it affects payments posted from then on.'),
    ('PaymentApplicationCode', 'IsActive', N'Only active codes can be picked when posting. Untick it to retire a code that has been used.'),
    ('PaymentTerm', 'AnnualPercentageRate', N'The APR of the whole remaining schedule when this term was saved, with the amount financed, finance charge and total of payments. Printed on the Loan Repayment Disclosure, which the nightly letter run sends while this says "to be sent".'),

    -- Payments page
    ('Payment', 'TotalAmount', N'The amount received, in dollars and cents: more than 0, and not more than the payoff (principal + interest + late fees) on the effective date. It''s applied to late fees first, then interest, then principal.'),
    ('Payment', 'EffectiveDate', N'The day the payment counts for: it pays interest through the day before. Can''t be in the future or before the loan opened. An earlier date than today recalculates the loan from that day.'),
    ('Payment', 'PaymentSource', N'Where the money came from: check, ACH or other.'),

    -- Users and permission templates (administrators only)
    ('AppUser', 'AdLogin', N'The person''s Nelnet sign-in name, for example jdoe@nelnet.net. Required, and each person can be added only once. They''re matched to their account at their first sign-in.'),
    ('AppUser', 'DisplayName', N'The name shown in the top bar, history and notes. Up to 100 characters. If left blank, the sign-in name is used.'),
    ('AppUser', 'IsActive', N'Untick this to stop the person signing in, without losing their history. You can''t change this on your own account.'),
    ('AppUser', 'IsAdmin', N'Administrators can add users and set permissions. You can''t change this on your own account, and you can''t change your own permissions.'),
    ('PermissionTemplate', 'Name', N'A name for this set of permissions, for example Call Center Rep. Required, up to 50 characters, and no two templates can share it.'),
    ('PermissionTemplate', 'Description', N'Who the template is for. Optional, up to 200 characters. Applying a template copies it onto a user once; changing the template later doesn''t change users it was applied to.'),
    -- Loan Entry page (Q-80) and where a loan came from (R-29)
    ('Loan', 'SourceAgencyCode', N'The agency that sent the loan, from its Loan Load API key. On the Loan Entry page, pick the agency the loan comes from; the loan is recorded as sent by it. Can''t be changed later.'),
    ('Loan', 'SourceLoanId', N'The loan''s ID on the agency''s system. Required, up to 50 characters. It must be new for that agency: a loan whose ID is already loaded is reported as already on file, and nothing changes.'),
    ('Loan', 'SourceAccountNumber', N'The account number the agency''s system uses for this loan. Optional, up to 50 characters. If given, no other loan from the same agency can have it. Can''t be changed later.'),
    ('LoanLoadBatch', 'BatchId', N'A label for this batch in the batch log, up to 50 characters. Optional on the Loan Entry page: left blank, it''s SCREEN- and the date and time. It doesn''t have to be unique.'),
    -- Billing Groups page and group payments (Q-96)
    ('BillingGroup', 'Description', N'A note for staff about the group, for example why it was set up. Optional, up to 100 characters. It isn''t printed on bills.'),
    ('BillingGroup', 'AchRoutingNumber', N'The bank''s 9-digit ABA routing number, for the one ACH debit that pays every loan in the group. The check digit is checked. Saving it puts every loan in the group on ACH with these details, and takes the lender''s ACH discount off each loan''s rate the first time.'),
    ('BillingGroup', 'AchAccountNumber', N'The borrower''s bank account number, 4 to 17 digits. Stored encrypted and shown masked. Every loan in the group is debited from this account, in one debit.'),
    ('GroupPayment', 'TotalAmount', N'The amount the borrower paid, in dollars and cents. It''s split across the group''s active loans by each loan''s scheduled payment; leftover cents go to the loan with the largest one. A share bigger than its loan''s payoff pays that loan off and the rest goes to the others. Can''t be more than the whole group owes on the effective date.'),
    ('GroupPayment', 'EffectiveDate', N'The day the payment counts for, on every loan: it pays interest through the day before. Can''t be in the future or before any of the loans opened.'),
    ('GroupPayment', 'PaymentSource', N'Where the money came from: check, ACH or other. Every loan''s piece records the same source.'),
    ('GroupPayment', 'ApplicationCode', N'Optional. A payment code applies every loan''s piece the same way: to one balance, or the standard way (late fees, interest, principal). A loan''s piece can''t be more than that balance; the rest goes to the other loans.'),
    -- Monthly bills (Q-97): lender Billing tab, program, bill templates and messages
    ('LoanProgram', 'BillDaysBeforeDue', N'How many days before each due date the monthly bill is made, from 1 to 25. Usually 21. Loans in the same billing group must have the same number, so the group gets one bill.'),
    ('LoanProgram', 'DisclosureTemplateCode', N'The PDF this program''s Loan Repayment Disclosures (Loan Conversion to Repay letters) are filled from, uploaded on the Bill and Letter Templates page as a Repayment disclosure template. Programs of one lender can use different templates when their legal wording differs. Needed before the program''s first disclosure: new loans and changed terms wait until it''s chosen. Loans share a disclosure only if their programs use the same template.'),
    ('LoanProgram', 'DisclosureRepaymentTerms', N'Printed in the repayment disclosure''s Additional repayment terms box (page 1), for example prepayment terms. Optional, up to 1,000 characters.'),
    ('LoanProgram', 'DisclosureNotices', N'Printed in the repayment disclosure''s Additional loan information / notices box (page 2). Optional, up to 2,000 characters.'),
    ('Lender', 'PaymentAddressLine1', N'Where borrowers mail their payments, printed on every bill. Needed, with the city, before the lender''s first bill.'),
    ('Lender', 'PaymentCity', N'The payment mailing address''s city. Needed when there''s a payment address.'),
    ('Lender', 'PaymentCountryCode', N'The payment mailing address''s country, as 2 capital letters. US for the United States; the country isn''t printed for a US address.'),
    ('Lender', 'Website', N'Printed in the bill''s Website box. Optional. Must be a full https:// address, for example https://www.example.org.'),
    ('Lender', 'BillReferenceCode', N'Printed in the bill''s Reference / Routing Code box, for example a lockbox or payment processing code. Optional, up to 30 characters.'),
    ('Lender', 'BillTemplateCode', N'The PDF the lender''s monthly bills are filled from, uploaded on the Bill and Letter Templates page. Needed before the lender''s first bill. An inactive template stops the lender''s bills until another is chosen.'),
    ('CorrespondenceTemplate', 'TemplateCode', N'A short name for the template: 1 to 20 letters, digits, - or _. Uploading a PDF with a code that''s already used replaces that template''s PDF and raises its version.'),
    ('CorrespondenceTemplate', 'Description', N'What the template is for. Optional, up to 200 characters.'),
    ('CorrespondenceTemplate', 'Subject', N'The email''s subject line. Can use merge fields in curly brackets, such as the loan number field. Must not use a name that isn''t on the list.'),
    ('CorrespondenceTemplate', 'Body', N'The email''s plain text. Can use merge fields in curly brackets, such as the first name and amount past due fields. With the subject it must include the account number, loan number and role code fields.'),
    ('BillMessage', 'LenderId', N'The lender whose bills print this message.'),
    ('BillMessage', 'LoanTypeCode', N'Optional. A program''s message is printed instead of an all-programs message on bills whose loans are all in that program.'),
    ('BillMessage', 'Title', N'The message''s heading on the bill. Required, up to 100 characters.'),
    ('BillMessage', 'Body', N'The message, as plain text. Required, up to 1,000 characters. Long messages are printed smaller to fit the box.'),
    ('BillMessage', 'StartDate', N'The first bill date the message is printed on. Required.'),
    ('BillMessage', 'EndDate', N'The last bill date the message is printed on. Blank means until it''s changed. Can''t be before the start date.')
) AS s (EntityName, FieldName, HelpText)
ON t.EntityName = s.EntityName AND t.FieldName = s.FieldName
WHEN MATCHED AND t.HelpText COLLATE Latin1_General_BIN2 <> s.HelpText COLLATE Latin1_General_BIN2 THEN
    UPDATE SET HelpText = s.HelpText
WHEN NOT MATCHED BY TARGET THEN
    INSERT (EntityName, FieldName, HelpText) VALUES (s.EntityName, s.FieldName, s.HelpText)
WHEN NOT MATCHED BY SOURCE THEN
    DELETE;

COMMIT;
