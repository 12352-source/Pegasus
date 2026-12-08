using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sls.Application.Editing;
using Sls.Application.LoanLoad;
using Sls.Application.Reference;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Infrastructure;

namespace Sls.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddSlsApplication(this IServiceCollection services)
    {
        services.AddScoped<IFieldPermissionService, FieldPermissionService>();
        services.AddScoped<SaveAllowances>();
        services.AddScoped<ISaveChangesGuard, PermissionGuard>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<AuditHistoryService>();
        services.AddScoped<LenderService>();
        services.AddScoped<PaymentCodeService>();
        services.AddScoped<DefermentTypeService>();
        services.AddScoped<DefermentRunner>();
        services.AddScoped<DefermentService>();
        services.AddScoped<Reporting.DeferredLoansReportService>();
        services.AddScoped<Reporting.ForgivenessQueryService>();
        services.AddScoped<Reporting.ForgivenessBatchService>();
        services.AddScoped<Reporting.ForgivenessPostingService>();
        services.AddScoped<JobRuns.JobRunService>();
        services.AddScoped<JobRuns.JobStatusSignal>();
        services.AddScoped<JobRuns.JobRunRecorder>();
        services.TryAddSingleton(sp => JobRuns.SchedulerOptions.From(sp.GetService<Microsoft.Extensions.Configuration.IConfiguration>()));
        services.TryAddSingleton(sp => new JobRuns.NexusScheduler(sp.GetRequiredService<JobRuns.SchedulerOptions>()));
        services.AddScoped<JobRuns.JobScheduleService>();
        services.AddScoped<JobRuns.JobSchedulerService>();
        services.AddScoped<LoanProgramService>();
        services.AddSingleton<FieldHelpCache>();
        services.AddScoped<FieldHelpService>();
        services.AddScoped<VariableRateService>();
        services.AddScoped<LoanLoadService>();
        services.AddScoped<ApiClientService>();
        services.AddScoped<AccountAccess.AccountAccessService>();
        services.AddScoped<LoanEntryService>();
        services.AddScoped<RevealService>();
        services.AddScoped<PersonService>();
        services.AddScoped<PersonNoteService>();
        services.AddScoped<LoanService>();
        services.AddScoped<PaymentTermService>();
        services.AddSingleton<BusinessClock>();
        services.AddScoped<PaymentService>();
        services.AddScoped<BillingGroupService>();
        services.AddScoped<BillingGroupAssigner>();
        services.AddScoped<Billing.BillingService>();
        services.AddScoped<Billing.BillTemplateService>();
        services.AddScoped<Letters.DisclosureService>();
        services.AddScoped<Billing.BillMessageService>();
        services.AddScoped<AccrualService>();
        services.AddScoped<DelinquencyService>();
        services.AddScoped<DelinquencyActionService>();
        services.AddScoped<LateFeeWaiverService>();
        services.AddScoped<LoanFeeService>();
        services.AddSingleton<Ach.IAchFileStore, Ach.FolderAchFileStore>();
        services.AddScoped<Ach.AchOriginationService>();
        services.AddScoped<Ach.AchReturnService>();
        services.AddScoped<Ach.AchReturnPickup>();
        services.AddScoped<Ach.AchFileService>();
        services.AddScoped<Ach.AchExceptionService>();
        services.AddScoped<Ach.AchReturnRuleService>();
        services.AddScoped<LoanTimelineService>();
        services.AddScoped<LoanTimelineBackfill>();
        services.AddScoped<ScraBenefitService>();
        services.AddScoped<Reporting.SystemSettingService>();
        services.AddScoped<Reporting.EndOfDayService>();
        services.AddScoped<Reporting.CashNonCashReportService>();
        services.AddScoped<Reporting.BillsMadeReportService>();
        services.AddScoped<Reporting.DisclosuresMadeReportService>();
        services.AddScoped<Reporting.UserActivityReportService>();
        services.AddScoped<Reporting.DelinquentLoansReportService>();
        services.AddScoped<Scra.ScraCheckService>();
        services.AddScoped<Mail.EmailServerService>();
        services.AddScoped<Mail.EmailTemplateService>();
        services.AddScoped<Mail.IEmailSender>(sp => sp.GetRequiredService<Mail.EmailServerService>());
        // The print folder; the AWS area replaces it with an S3 store (docs/10-portability-plan.md, B).
        services.TryAddSingleton<IPrintFileStore, FolderPrintFileStore>();
        return services;
    }
}
