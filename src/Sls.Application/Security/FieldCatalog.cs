using System.Reflection;
using System.Text.RegularExpressions;
using Sls.Domain;

namespace Sls.Application.Security;

public readonly record struct FieldKey(string Entity, string Field);

/// <param name="MaxAccess">The most any user can be granted on this field, whatever their permission rows say.</param>
public sealed record CatalogField(string Entity, string Field, string Label, string MaxAccess);

public sealed record CatalogEntity(string Entity, string Label, string Page, IReadOnlyList<CatalogField> Fields);

/// <summary>
/// Every field that can be granted N / I / U, grouped by entity (docs/03-security-and-permissions.md).
/// Built from the Domain classes, so a new column shows up on the permission grid automatically.
/// </summary>
public static partial class FieldCatalog
{
    public const string CreateField = "_Create";
    public const string DeleteField = "_Delete";
    public const string LoanEntryPage = "Loan Entry";
    public const string CashNonCashPage = "Cash / Non-Cash Report";
    public const string BillingGroupsPage = "Billing Groups";
    public const string BillingStatementsPage = "Billing Statements";
    public const string RepaymentDisclosuresPage = "Repayment Disclosures";
    public const string ScraChecksPage = "SCRA Checks";
    public const string AchFilesPage = "ACH Files";
    public const string AchExceptionsPage = "ACH Exceptions";
    public const string AchReturnRulesPage = "ACH Return Rules";
    public const string ForgivenessBatchesPage = "Forgiveness Batches";
    public const string JobRunsPage = "Job Runs";
    public const string JobSchedulePage = "Job Schedule";

    /// <summary>Only administrators can change these; they are not on the permission grid.</summary>
    public static readonly IReadOnlySet<string> AdminEntities = new HashSet<string>
    {
        nameof(AppUser), nameof(UserFieldPermission), nameof(PermissionTemplate),
        nameof(PermissionTemplateField), nameof(EmailServerSetting), nameof(ApiClient), nameof(SystemSetting),
    };

    private enum Kind
    {
        Editable,          // staff maintain it
        AppendOnly,        // staff add rows but never edit them (payments are reversed, not changed)
        SystemMaintained,  // written by jobs; staff can at most view
    }

    private static readonly (Type Type, string Page, Kind Kind)[] Definitions =
    [
        (typeof(Person), "People", Kind.Editable),
        (typeof(PersonAddress), "People", Kind.Editable),
        (typeof(PersonPhone), "People", Kind.Editable),
        (typeof(PersonNote), "People", Kind.AppendOnly), // Q-66: notes are permanent
        (typeof(Lender), "Lenders", Kind.Editable),
        (typeof(LoanProgram), "Loan Programs", Kind.Editable),
        (typeof(LoanProgramDelinquencyStep), "Loan Programs", Kind.Editable),
        (typeof(DefermentType), "Deferment Types", Kind.Editable),                 // R-81, Q-134: the control table of deferment types
        (typeof(LoanProgramDefermentType), "Loan Programs", Kind.Editable),        // R-81: which types a program allows
        (typeof(VariableRateSchedule), "Variable Rates", Kind.Editable),
        (typeof(VariableRateEntry), "Variable Rates", Kind.Editable),
        (typeof(Loan), "Loans", Kind.Editable),
        (typeof(LoanParty), "Loans", Kind.Editable),
        (typeof(PaymentTerm), "Payment Terms", Kind.Editable),
        (typeof(Payment), "Payments", Kind.AppendOnly),
        (typeof(PaymentApplicationCode), "Payment Codes", Kind.Editable), // Q-91
        (typeof(BillingGroup), BillingGroupsPage, Kind.Editable),          // Q-96
        (typeof(GroupPayment), "Payments", Kind.AppendOnly),               // Q-96: reversed as a whole, never edited
        // Q-97: bills are made by the billing run; Add new records = re-making one. Only the print status changes.
        (typeof(BillingStatement), BillingStatementsPage, Kind.AppendOnly),
        (typeof(BillingStatementLoan), BillingStatementsPage, Kind.SystemMaintained),
        (typeof(BillMessage), "Bill Messages", Kind.Editable),
        // Q-89: made by the nightly letter run; Add new records = asking for one. Only the print status changes.
        (typeof(RepaymentDisclosure), RepaymentDisclosuresPage, Kind.AppendOnly),
        (typeof(RepaymentDisclosureLoan), RepaymentDisclosuresPage, Kind.SystemMaintained),
        (typeof(LoanDailyInterest), "Loans", Kind.SystemMaintained),
        // Q-101: written only by API callers with account access, as proof of consent and owed notices.
        (typeof(LoanAchAuthorization), "Loans", Kind.SystemMaintained),
        (typeof(EmailChangeNotice), "People", Kind.SystemMaintained),
        (typeof(LoanDelinquencyAction), "Delinquency Actions", Kind.SystemMaintained),
        (typeof(LoanLateFee), "Delinquency Actions", Kind.SystemMaintained), // Q-113: written by the nightly delinquency job
        (typeof(LoanLateFeeWaiver), "Delinquency Actions", Kind.AppendOnly), // Q-34: waiving a late fee needs Add new records; undoing it needs Is Reversed = U
        (typeof(LoanFee), "Delinquency Actions", Kind.AppendOnly), // Q-137 – Q-139: charging a skip tracing fee needs Add new records; waiving needs Waived Amount = U
        (typeof(LoanFeeWaiver), "Delinquency Actions", Kind.AppendOnly), // undoing a returned payment or skip tracing fee waiver needs Is Reversed = U
        // R-109 - R-116: built and loaded by the ACH jobs; staff can view them. The page and its permissions come with the ACH pages.
        (typeof(AchFile), AchFilesPage, Kind.AppendOnly), // Add new records = loading a bank file by hand; Content = downloading a file; the jobs write the rest
        (typeof(AchEntry), AchFilesPage, Kind.SystemMaintained),
        (typeof(AchReturn), AchExceptionsPage, Kind.SystemMaintained),
        (typeof(AchNotificationOfChange), AchExceptionsPage, Kind.SystemMaintained), // staff apply or reject one: Status = U (R-114)
        (typeof(AchReturnRule), AchReturnRulesPage, Kind.Editable),                 // R-113: what happens after each return code
        // R-123: Add new records = saving a list from the Forgiveness Query; Status = U submits or discards it. The list's rows are written by the system.
        (typeof(ForgivenessBatch), ForgivenessBatchesPage, Kind.AppendOnly),
        (typeof(ForgivenessBatchLoan), ForgivenessBatchesPage, Kind.SystemMaintained),
        (typeof(JobSchedule), JobSchedulePage, Kind.SystemMaintained),   // R-132 – R-138: any field at I opens the page; Is Enabled, Schedule Type, Time Of Day and Interval Minutes = U change the schedule; Run Requested At Utc = U is Run now
        (typeof(JobRun), JobRunsPage, Kind.SystemMaintained),            // R-126 – R-131: written by the job wrapper; any field at I opens the page and shows the status light; Reviewed At Utc = U marks a run reviewed
        (typeof(AchSettlement), AchFilesPage, Kind.Editable),                       // Q-162 d: the bank's settled amount per lender and day, typed in on the Daily totals
        (typeof(LoanScraBenefit), "Loans", Kind.AppendOnly), // Q-92: recording a benefit needs Add new records; ending or cancelling it needs End Date / Is Cancelled = U
        (typeof(LoanDeferment), "Loans", Kind.AppendOnly), // R-80, R-81: granting one needs Add new records (and Is Restricted Type = U for a restricted type); moving or ending it needs End Date = U
        (typeof(LoanDelinquencyDelivery), "Delinquency Actions", Kind.SystemMaintained), // 2026-11-18: who a late email or letter went to
        (typeof(LoanCreditReportHistory), "Credit Report History", Kind.SystemMaintained),
        (typeof(Metro2File), "Metro 2 Files", Kind.SystemMaintained),
        (typeof(CorrespondenceTemplate), "Correspondence Templates", Kind.Editable),
        (typeof(GeneratedLetter), "Generated Letters", Kind.SystemMaintained),
        // Q-80: Add new records = keying loans in on the Loan Entry page (the batch log itself is view only).
        (typeof(LoanLoadBatch), LoanEntryPage, Kind.AppendOnly),
        // Q-83: seeing any of these opens the report; Status and Review Note = U marks advices reviewed.
        (typeof(CashNonCashAdvice), CashNonCashPage, Kind.SystemMaintained),
        (typeof(LoanTransaction), CashNonCashPage, Kind.SystemMaintained),
        // Q-105: Add new records = making a request file; Status = U loads a return file. Results are written by the system.
        (typeof(ScraCheck), ScraChecksPage, Kind.AppendOnly),
        (typeof(ScraCheckPerson), ScraChecksPage, Kind.SystemMaintained),
    ];

    /// <summary>Exceptions that staff may update on append-only or system-maintained entities.</summary>
    private static readonly HashSet<FieldKey> StaffUpdatable =
    [
        new(nameof(Payment), nameof(Payment.IsReversed)),                         // reversing a payment
        new(nameof(GroupPayment), nameof(GroupPayment.IsReversed)),               // reversing a group payment (Q-96)
        new(nameof(LoanLateFeeWaiver), nameof(LoanLateFeeWaiver.IsReversed)),     // undoing a late fee waiver (Q-34, Q-151)
        new(nameof(LoanFeeWaiver), nameof(LoanFeeWaiver.IsReversed)),               // undoing a returned payment or skip tracing fee waiver
        new(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.Status)),  // applying or rejecting a bank's notification of change (R-114)
        new(nameof(AchReturn), nameof(AchReturn.ResolvedDate)),                       // staff mark an exception handled (R-115)
        new(nameof(AchEntry), nameof(AchEntry.ResolvedDate)),
        new(nameof(AchEntry), nameof(AchEntry.RetryRequestedDate)),                   // staff ask for a returned debit to be tried again (2026-11-23)
        new(nameof(AchFile), nameof(AchFile.ResolvedDate)),
        new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.Status)),                 // submitting or discarding a saved forgiveness batch (R-123, 2026-11-30)
        new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.ReversedAtUtc)),          // reversing a forgiveness, one loan or a whole batch (R-124, 2026-11-30)
        new(nameof(JobSchedule), nameof(JobSchedule.IsEnabled)),                     // changing the job schedule (R-135, 2026-12-01)
        new(nameof(JobSchedule), nameof(JobSchedule.ScheduleType)),
        new(nameof(JobSchedule), nameof(JobSchedule.TimeOfDay)),
        new(nameof(JobSchedule), nameof(JobSchedule.IntervalMinutes)),
        new(nameof(JobSchedule), nameof(JobSchedule.RunRequestedAtUtc)),                // Run now
        new(nameof(JobRun), nameof(JobRun.ReviewedAtUtc)),                              // marking a Warning or Error job run reviewed (R-129, 2026-12-01)
        new(nameof(LoanFee), nameof(LoanFee.WaivedAmount)),                       // waiving a returned payment or skip tracing fee (Q-137, Q-139)
        new(nameof(LoanScraBenefit), nameof(LoanScraBenefit.EndDate)),            // ending an SCRA benefit (Q-152)
        new(nameof(LoanScraBenefit), nameof(LoanScraBenefit.IsCancelled)),        // cancelling one entered by mistake
        new(nameof(LoanScraBenefit), nameof(LoanScraBenefit.CancelReason)),
        new(nameof(LoanDeferment), nameof(LoanDeferment.IsRestrictedType)),       // granting a restricted type such as forbearance (R-81, 2026-11-18)
        new(nameof(LoanDeferment), nameof(LoanDeferment.IsGrantedWhilePastDue)),  // deferring a loan that is behind (Q-135 b, 2026-11-19)
        new(nameof(LoanDeferment), nameof(LoanDeferment.IsBackDated)),            // a start date before today (Q-135)
        new(nameof(LoanDeferment), nameof(LoanDeferment.ExpectedEndDate)),        // moving or ending a deferment early (Q-133)
        new(nameof(LoanDeferment), nameof(LoanDeferment.EndDate)),
        new(nameof(LoanDeferment), nameof(LoanDeferment.Status)),
        new(nameof(LoanDeferment), nameof(LoanDeferment.Note)),
        new(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.Status)), // recording a call outcome
        new(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.CompletedDate)),
        new(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.Outcome)),
        new(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.Notes)),
        new(nameof(GeneratedLetter), nameof(GeneratedLetter.PrintStatus)),        // marking letters printed / mailed
        new(nameof(BillingStatement), nameof(BillingStatement.PrintStatus)),      // marking bills printed / mailed (Q-97)
        new(nameof(RepaymentDisclosure), nameof(RepaymentDisclosure.Status)),     // marking disclosures printed / mailed (Q-89)
        new(nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.Status)),         // marking an advice reviewed
        new(nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.ReviewNote)),
        new(nameof(ScraCheck), nameof(ScraCheck.Status)),                         // loading a DMDC return file (Q-105)
    ];

    /// <summary>What a saved term records for its Loan Repayment Disclosure (Q-88), worked out by the payoff check.</summary>
    public static readonly string[] PaymentTermDisclosureFields =
    [
        nameof(PaymentTerm.AnnualPercentageRate), nameof(PaymentTerm.AmountFinanced), nameof(PaymentTerm.FinanceCharge),
        nameof(PaymentTerm.TotalOfPayments), nameof(PaymentTerm.NumberOfPaymentsLeft), nameof(PaymentTerm.FinalPaymentAmount),
        nameof(PaymentTerm.FinalPaymentDueDate), nameof(PaymentTerm.DisclosureStatus),
    ];

    /// <summary>Assigned or calculated by the system: can be viewed, never edited.</summary>
    private static readonly HashSet<string> SystemAssigned =
    [
        nameof(Person.AccountNumber), nameof(Loan.LoanNumber), nameof(Loan.SourceLoanId), nameof(Loan.SourceAccountNumber), nameof(Loan.SourceAgencyCode),
        nameof(Payment.TotalAmount), nameof(CorrespondenceTemplate.Version), nameof(Person.IdentityTheftDecidedByUserId),
        .. PaymentTermDisclosureFields,
    ];

    /// <summary>
    /// Set when the record is added, then fixed. Codes other systems send us (a renamed lender
    /// code would break the next loan load), keys, and links from a child row to its parent.
    /// </summary>
    private static readonly HashSet<FieldKey> FixedAfterCreate =
    [
        new(nameof(Lender), nameof(Lender.LenderCode)),
        new(nameof(LoanProgram), nameof(LoanProgram.LoanTypeCode)),
        new(nameof(LoanProgram), nameof(LoanProgram.LenderId)), // loans point at (program, lender)
        new(nameof(LoanProgramDelinquencyStep), nameof(LoanProgramDelinquencyStep.DelinquencyStepId)),
        new(nameof(LoanProgramDelinquencyStep), nameof(LoanProgramDelinquencyStep.LoanTypeCode)),
        new(nameof(DefermentType), nameof(DefermentType.DefermentTypeCode)),
        new(nameof(LoanProgramDefermentType), nameof(LoanProgramDefermentType.LoanTypeCode)),
        new(nameof(LoanProgramDefermentType), nameof(LoanProgramDefermentType.DefermentTypeCode)),
        new(nameof(VariableRateEntry), nameof(VariableRateEntry.VariableRateScheduleId)),
        new(nameof(Loan), nameof(Loan.LenderId)),
        new(nameof(Loan), nameof(Loan.LoanTypeCode)),
        new(nameof(LoanParty), nameof(LoanParty.LoanId)),
        new(nameof(LoanParty), nameof(LoanParty.PersonId)),
        new(nameof(PersonAddress), nameof(PersonAddress.PersonId)),
        new(nameof(PersonPhone), nameof(PersonPhone.PersonId)),
        new(nameof(PaymentTerm), nameof(PaymentTerm.LoanId)),
        // Q-91: payments posted with a code keep their own copy, but a code's meaning still never changes.
        new(nameof(PaymentApplicationCode), nameof(PaymentApplicationCode.ApplicationCode)),
        new(nameof(PaymentApplicationCode), nameof(PaymentApplicationCode.ApplicationMethod)),
        // Q-96: a group's borrower, lender and due day are set from its first loan and fixed; loans join on that basis.
        new(nameof(BillingGroup), nameof(BillingGroup.PersonId)),
        new(nameof(BillingGroup), nameof(BillingGroup.LenderId)),
        new(nameof(BillingGroup), nameof(BillingGroup.PaymentDueDay)),
        new(nameof(BillingGroup), nameof(BillingGroup.GroupNumber)), // Q-106: printed on bills, so it never changes
    ];

    /// <summary>
    /// A loan's balances and due dates (Q-59): changed only by payments, reversals and nightly jobs,
    /// so every change has a reason and the math stays consistent. Staff can view them.
    /// </summary>
    private static readonly HashSet<FieldKey> JobMaintained =
    [
        .. new[]
        {
            nameof(Loan.OriginalPrincipalAmount), nameof(Loan.PrincipalBalance), nameof(Loan.InterestAccrued),
            nameof(Loan.InterestPaid), nameof(Loan.LastAccrualDate), nameof(Loan.DateLastPaid),
            nameof(Loan.LateFeeAssessed), nameof(Loan.LateFeePaid), nameof(Loan.LateFeeWaived), nameof(Loan.NextPaymentDueDate),
            nameof(Loan.PaymentDueDay), nameof(Loan.PartialPaymentAmount), nameof(Loan.DaysPastDue),
            nameof(Loan.AmountPastDue), nameof(Loan.DateOfFirstDelinquency), nameof(Loan.AchRateDiscountApplied),
            nameof(Loan.LoanStatusDate), nameof(Loan.CurrentPaymentTermId), nameof(Loan.RepaymentTriggerDate), // Q-88: the term the next due date falls in; R-77: set by the load and the deferment
        }.Select(f => new FieldKey(nameof(Loan), f)),
        new(nameof(BillingGroup), nameof(BillingGroup.AchPrenoteDate)), // R-26: set by the nightly ACH job when it sends the group's prenote; cleared when the bank details change
    ];

    /// <summary>Internal columns that are never shown to anyone.</summary>
    private static readonly HashSet<string> Hidden = [nameof(AuditableEntity.RowVersion), nameof(Person.SsnHmac)];

    private static readonly HashSet<Type> ScalarTypes =
    [
        typeof(string), typeof(bool), typeof(byte), typeof(int), typeof(long), typeof(decimal),
        typeof(DateOnly), typeof(TimeOnly), typeof(DateTime), typeof(Guid), typeof(byte[]),
    ];

    public static IReadOnlyList<CatalogEntity> Entities { get; } = Definitions.Select(Build).ToList();

    private static readonly Dictionary<FieldKey, CatalogField> ByKey =
        Entities.SelectMany(e => e.Fields).ToDictionary(f => new FieldKey(f.Entity, f.Field));

    /// <summary>Unknown fields get N, so anything not in the catalog is denied.</summary>
    public static string MaxAccess(string entity, string field) =>
        ByKey.TryGetValue(new(entity, field), out var f) ? f.MaxAccess : AccessLevels.None;

    public static bool Contains(FieldKey key) => ByKey.ContainsKey(key);

    /// <summary>A loan balance or due date field that only payments and jobs change (Q-59). The user activity reports leave these to the financial report.</summary>
    public static bool IsJobMaintained(string entity, string field) => JobMaintained.Contains(new FieldKey(entity, field));

    public static CatalogEntity? Find(string entity) => Entities.FirstOrDefault(e => e.Entity == entity);

    private static CatalogEntity Build((Type Type, string Page, Kind Kind) definition)
    {
        var (type, page, kind) = definition;
        var entity = type.Name;

        var fields = new List<CatalogField>
        {
            new(entity, CreateField, "Add new records", kind == Kind.SystemMaintained ? AccessLevels.None : AccessLevels.Update),
            new(entity, DeleteField, "Delete records", kind == Kind.Editable ? AccessLevels.Update : AccessLevels.None),
        };

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (!ScalarTypes.Contains(propertyType) || Hidden.Contains(property.Name)) continue;

            var key = new FieldKey(entity, property.Name);
            var readOnly = property.Name == entity + "Id"
                || SystemAssigned.Contains(property.Name)
                || FixedAfterCreate.Contains(key)
                || JobMaintained.Contains(key)
                || AuditableEntity.StandardColumns.Contains(property.Name)
                || kind != Kind.Editable;
            var max = readOnly && !StaffUpdatable.Contains(key) ? AccessLevels.Inquiry : AccessLevels.Update;
            fields.Add(new(entity, property.Name, Humanize(property.Name), max));
        }

        return new CatalogEntity(entity, Humanize(entity), page, fields);
    }

    /// <summary>"AchRoutingNumber" → "Ach Routing Number".</summary>
    public static string Humanize(string name) => WordBoundary().Replace(name, " ");

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordBoundary();
}
