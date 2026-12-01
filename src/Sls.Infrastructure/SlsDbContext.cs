using Microsoft.EntityFrameworkCore;
using Sls.Domain;

namespace Sls.Infrastructure;

public class SlsDbContext(DbContextOptions<SlsDbContext> options) : DbContext(options)
{
    public const string AccountNumberSequence = "PersonAccountNumberSeq";
    public const string LoanNumberSequence = "LoanNumberSeq";

    public DbSet<Person> People => Set<Person>();
    public DbSet<PersonAddress> PersonAddresses => Set<PersonAddress>();
    public DbSet<PersonPhone> PersonPhones => Set<PersonPhone>();
    public DbSet<PersonNote> PersonNotes => Set<PersonNote>();
    public DbSet<Lender> Lenders => Set<Lender>();
    public DbSet<LoanProgram> LoanPrograms => Set<LoanProgram>();
    public DbSet<LoanProgramDelinquencyStep> LoanProgramDelinquencySteps => Set<LoanProgramDelinquencyStep>();
    public DbSet<VariableRateSchedule> VariableRateSchedules => Set<VariableRateSchedule>();
    public DbSet<VariableRateEntry> VariableRateEntries => Set<VariableRateEntry>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanParty> LoanParties => Set<LoanParty>();
    public DbSet<PaymentTerm> PaymentTerms => Set<PaymentTerm>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentApplicationCode> PaymentApplicationCodes => Set<PaymentApplicationCode>();
    public DbSet<LoanDelinquencyAction> LoanDelinquencyActions => Set<LoanDelinquencyAction>();
    public DbSet<LoanLateFee> LoanLateFees => Set<LoanLateFee>();
    public DbSet<LoanLateFeeWaiver> LoanLateFeeWaivers => Set<LoanLateFeeWaiver>();
    public DbSet<LoanFeeWaiver> LoanFeeWaivers => Set<LoanFeeWaiver>();
    public DbSet<AchFile> AchFiles => Set<AchFile>();
    public DbSet<AchEntry> AchEntries => Set<AchEntry>();
    public DbSet<AchReturn> AchReturns => Set<AchReturn>();
    public DbSet<AchNotificationOfChange> AchNotifications => Set<AchNotificationOfChange>();
    public DbSet<AchReturnRule> AchReturnRules => Set<AchReturnRule>();
    public DbSet<AchSettlement> AchSettlements => Set<AchSettlement>();
    public DbSet<ForgivenessBatch> ForgivenessBatches => Set<ForgivenessBatch>();
    public DbSet<ForgivenessBatchLoan> ForgivenessBatchLoans => Set<ForgivenessBatchLoan>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();
    public DbSet<JobSchedule> JobSchedules => Set<JobSchedule>();
    public DbSet<JobSchedulerStatus> JobSchedulerStatuses => Set<JobSchedulerStatus>();
    public DbSet<LoanFee> LoanFees => Set<LoanFee>();
    public DbSet<LoanScraBenefit> LoanScraBenefits => Set<LoanScraBenefit>();
    public DbSet<DefermentType> DefermentTypes => Set<DefermentType>();
    public DbSet<LoanProgramDefermentType> LoanProgramDefermentTypes => Set<LoanProgramDefermentType>();
    public DbSet<LoanDeferment> LoanDeferments => Set<LoanDeferment>();
    public DbSet<LoanEvent> LoanEvents => Set<LoanEvent>();
    public DbSet<LoanDelinquencyDelivery> LoanDelinquencyDeliveries => Set<LoanDelinquencyDelivery>();
    public DbSet<LoanCreditReportHistory> LoanCreditReportHistory => Set<LoanCreditReportHistory>();
    public DbSet<Metro2File> Metro2Files => Set<Metro2File>();
    public DbSet<EmailServerSetting> EmailServerSettings => Set<EmailServerSetting>();
    public DbSet<CorrespondenceTemplate> CorrespondenceTemplates => Set<CorrespondenceTemplate>();
    public DbSet<GeneratedLetter> GeneratedLetters => Set<GeneratedLetter>();
    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<UserFieldPermission> UserFieldPermissions => Set<UserFieldPermission>();
    public DbSet<PermissionTemplate> PermissionTemplates => Set<PermissionTemplate>();
    public DbSet<PermissionTemplateField> PermissionTemplateFields => Set<PermissionTemplateField>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ApiClient> ApiClients => Set<ApiClient>();
    public DbSet<LoanLoadBatch> LoanLoadBatches => Set<LoanLoadBatch>();
    public DbSet<LoanLoadResult> LoanLoadResults => Set<LoanLoadResult>();
    public DbSet<LoanAchAuthorization> LoanAchAuthorizations => Set<LoanAchAuthorization>();
    public DbSet<EmailChangeNotice> EmailChangeNotices => Set<EmailChangeNotice>();
    public DbSet<LoanDailyInterest> LoanDailyInterest => Set<LoanDailyInterest>();
    public DbSet<AccrualRun> AccrualRuns => Set<AccrualRun>();
    public DbSet<FieldHelp> FieldHelp => Set<FieldHelp>();
    public DbSet<LoanTransaction> LoanTransactions => Set<LoanTransaction>();
    public DbSet<LoanBalanceSnapshot> LoanBalanceSnapshots => Set<LoanBalanceSnapshot>();
    public DbSet<CashNonCashRun> CashNonCashRuns => Set<CashNonCashRun>();
    public DbSet<CashNonCashAdvice> CashNonCashAdvices => Set<CashNonCashAdvice>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<BillingGroup> BillingGroups => Set<BillingGroup>();
    public DbSet<GroupPayment> GroupPayments => Set<GroupPayment>();
    public DbSet<BillingStatement> BillingStatements => Set<BillingStatement>();
    public DbSet<BillingStatementLoan> BillingStatementLoans => Set<BillingStatementLoan>();
    public DbSet<BillMessage> BillMessages => Set<BillMessage>();
    public DbSet<RepaymentDisclosure> RepaymentDisclosures => Set<RepaymentDisclosure>();
    public DbSet<RepaymentDisclosureLoan> RepaymentDisclosureLoans => Set<RepaymentDisclosureLoan>();
    public DbSet<ScraCheck> ScraChecks => Set<ScraCheck>();
    public DbSet<ScraCheckPerson> ScraCheckPeople => Set<ScraCheckPerson>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasSequence<long>(AccountNumberSequence).StartsAt(1).HasMax(AccountNumbers.MaxCounter);
        modelBuilder.HasSequence<long>(LoanNumberSequence).StartsAt(1).HasMax(LoanNumbers.MaxCounter);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SlsDbContext).Assembly);

        // Standard columns on every table: rowversion, plus created-by / updated-by pointing at AppUser.
        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(e => e.ClrType).ToList())
        {
            if (!typeof(AuditableEntity).IsAssignableFrom(type)) continue;
            var entity = modelBuilder.Entity(type);
            entity.Property(nameof(AuditableEntity.RowVersion)).IsRowVersion();
            entity.HasOne(typeof(AppUser)).WithMany().HasForeignKey(nameof(AuditableEntity.CreatedByUserId));
            entity.HasOne(typeof(AppUser)).WithMany().HasForeignKey(nameof(AuditableEntity.UpdatedByUserId));
        }

        // Financial records are never cascade-deleted.
        foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
