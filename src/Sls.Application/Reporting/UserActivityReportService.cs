using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

public enum ActivityReportKind { Financial, Demographic, Other, Control, Security }

/// <summary>Record is for the control and security reports, whose changes mostly aren't about a borrower.</summary>
public enum ActivitySort { User, Borrower, Record }

public sealed record ActivityField(string Field, string? OldValue, string? NewValue);

/// <summary>One changed record: everything one save did to it.</summary>
public sealed record ActivityChange(
    DateTime WhenLocal, int UserId, string UserName, string Action, string Kind, string Subject,
    string? AccountNumber, string? BorrowerName, int? LoanId, string? LoanNumber, IReadOnlyList<ActivityField> Fields);

/// <summary>One journal row someone caused (the financial report).</summary>
public sealed record ActivityMoney(
    long TransactionId, DateTime WhenLocal, int UserId, string UserName, string AccountNumber, string BorrowerName, int LoanId, string LoanNumber,
    string TransactionType, string? Source, DateOnly EffectiveDate, decimal Principal, decimal Interest, decimal LateFees, string? Note);

public sealed record ActivityUserLine(int UserId, string UserName, int Changes, int Borrowers, decimal Principal, decimal Interest, decimal LateFees);

public sealed record UserActivityReport(
    ActivityReportKind Kind, DateOnly Day, DateTime FromLocal, DateTime ToLocal, bool InProgress, ActivitySort Sort,
    IReadOnlyList<ActivityUserLine> Users, IReadOnlyList<ActivityChange> Changes, IReadOnlyList<ActivityMoney> Money)
{
    public int Total => Kind == ActivityReportKind.Financial ? Money.Count : Changes.Count;
    public ActivityUserLine Totals => new(0, "Total", Users.Sum(u => u.Changes), Users.Sum(u => u.Borrowers), Users.Sum(u => u.Principal), Users.Sum(u => u.Interest), Users.Sum(u => u.LateFees));
}

/// <summary>
/// Reports › Financial / Demographic / Other / Control / Security (R-62 – R-66, docs/09-reports.md, "Daily user activity
/// reports"): what staff and API keys changed on one business day. Money comes from the transaction journal, everything
/// else from the audit log. SYSTEM (the nightly jobs and loan loads) is left out, and so are reveals of masked values.
/// </summary>
public class UserActivityReportService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SystemSettingService settings, BusinessClock business)
{
    private static readonly HashSet<string> DemographicEntities = [nameof(Person), nameof(PersonAddress), nameof(PersonPhone)];

    private static readonly HashSet<string> ControlEntities =
    [
        nameof(Lender), nameof(LoanProgram), nameof(LoanProgramDelinquencyStep), nameof(VariableRateSchedule), nameof(VariableRateEntry),
        nameof(SystemSetting), nameof(EmailServerSetting), nameof(CorrespondenceTemplate), nameof(BillMessage), nameof(PaymentApplicationCode),
        nameof(BillingGroup),
    ];

    private static readonly HashSet<string> SecurityEntities =
    [
        nameof(AppUser), nameof(UserFieldPermission), nameof(PermissionTemplate), nameof(PermissionTemplateField), nameof(ApiClient),
    ];

    /// <summary>Not on the "other" report: notes are only commentary, and money is on the financial report.</summary>
    private static readonly HashSet<string> LeftOutOfOther = [nameof(PersonNote), nameof(Payment), nameof(GroupPayment)];

    /// <summary>Permission rows by the hundred (a template applied) are shown as one change per user or template.</summary>
    private static readonly HashSet<string> PermissionRowEntities = [nameof(UserFieldPermission), nameof(PermissionTemplateField)];

    private static readonly string[] NameFields =
        [nameof(Lender.LenderName), nameof(LoanProgram.LoanProgramName), nameof(VariableRateSchedule.Label), nameof(ApiClient.Name),
         nameof(AppUser.DisplayName), nameof(BillMessage.Title), nameof(CorrespondenceTemplate.TemplateCode), nameof(SystemSetting.SettingKey)];

    public static string Title(ActivityReportKind kind) => kind switch
    {
        ActivityReportKind.Financial => "Financial updates",
        ActivityReportKind.Demographic => "Demographic updates",
        ActivityReportKind.Other => "Other updates",
        ActivityReportKind.Control => "Control record updates",
        _ => "Security changes",
    };

    public static string Slug(ActivityReportKind kind) => kind.ToString().ToLowerInvariant();

    public static ActivityReportKind? KindFromSlug(string? slug) =>
        Enum.GetValues<ActivityReportKind>().Cast<ActivityReportKind?>().FirstOrDefault(k => Slug(k!.Value) == slug?.ToLowerInvariant());

    /// <summary>The guide that explains the page (docs/help).</summary>
    public const string HelpGuide = "user-activity";

    public static string SortName(ActivitySort sort) => sort switch
    {
        ActivitySort.Borrower => "By borrower",
        ActivitySort.Record => "By kind of record",
        _ => "By user",
    };

    public static ActivitySort[] SortsFor(ActivityReportKind kind) => kind is ActivityReportKind.Control or ActivityReportKind.Security
        ? [ActivitySort.User, ActivitySort.Record]
        : [ActivitySort.User, ActivitySort.Borrower];

    public static string ActionName(string action) => action switch
    {
        AuditActions.Insert => "Added",
        AuditActions.Delete => "Deleted",
        _ => "Changed",
    };

    public async Task<bool> CanViewAsync(ActivityReportKind kind, CancellationToken ct = default) =>
        CanView(await permissions.GetForCurrentUserAsync(ct), kind);

    /// <summary>Also used by the menu. Each report is open to whoever can see the page it covers; security changes to administrators only.</summary>
    public static bool CanView(PermissionSet set, ActivityReportKind kind) => kind switch
    {
        ActivityReportKind.Financial => set.CanViewPage("Payments"),
        ActivityReportKind.Demographic => set.CanViewPage("People"),
        ActivityReportKind.Other => set.CanViewPage("Loans"),
        ActivityReportKind.Control => set.IsAdmin || ControlEntities.Any(e => CanSeeControlEntity(set, e)),
        _ => set.IsAdmin,
    };

    /// <summary>A control record is shown to whoever can see its page; settings and the mail server only to administrators.</summary>
    private static bool CanSeeControlEntity(PermissionSet set, string entity) =>
        set.IsAdmin || (!FieldCatalog.AdminEntities.Contains(entity) && FieldCatalog.Find(entity) is { } e && set.CanViewPage(e.Page));

    /// <summary>The page's starting day: the last business day that has ended.</summary>
    public async Task<DateOnly> LatestDayAsync(CancellationToken ct = default) =>
        CashNonCashRules.LastEndedDay(business.Now, await settings.BusinessDayCutoffAsync(ct)).Day;

    public async Task<UserActivityReport> GetAsync(ActivityReportKind kind, DateOnly day, ActivitySort sort, CancellationToken ct = default)
    {
        if (!await CanViewAsync(kind, ct)) throw new FieldPermissionException([$"view the {Title(kind).ToLowerInvariant()} report"]);
        if (!SortsFor(kind).Contains(sort)) sort = ActivitySort.User;

        var (startLocal, endLocal) = CashNonCashRules.DayWindow(day, await settings.BusinessDayCutoffAsync(ct));
        var from = business.ToUtc(startLocal);
        var to = business.ToUtc(endLocal);
        var inProgress = business.Now < endLocal;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var set = await permissions.GetForCurrentUserAsync(ct);
        return kind == ActivityReportKind.Financial
            ? await FinancialAsync(db, day, startLocal, endLocal, from, to, inProgress, sort, ct)
            : await AuditedAsync(db, set, kind, day, startLocal, endLocal, from, to, inProgress, sort, ct);
    }

    // ---- Financial: the journal rows people caused -------------------------------------------------------------------

    private async Task<UserActivityReport> FinancialAsync(
        SlsDbContext db, DateOnly day, DateTime startLocal, DateTime endLocal, DateTime from, DateTime to, bool inProgress, ActivitySort sort, CancellationToken ct)
    {
        var rows = await db.LoanTransactions.AsNoTracking()
            .Where(t => t.CreatedAtUtc > from && t.CreatedAtUtc <= to && t.CreatedByUserId != AppUser.SystemUserId)
            .Select(t => new
            {
                t.LoanTransactionId, t.CreatedAtUtc, t.CreatedByUserId, t.LoanId, t.Loan.LoanNumber, t.TransactionType,
                // Only a payment or reversal has a source: the interest and recalculation rows it causes belong to the same payment, but aren't "by check".
                Source = t.Payment == null || (t.TransactionType != TransactionTypes.Payment && t.TransactionType != TransactionTypes.Reversal) ? null : t.Payment.PaymentSource,
                t.EffectiveDate, t.PrincipalChange, t.InterestChange, t.LateFeeChange, t.Note,
            })
            .ToListAsync(ct);

        var users = await UserNamesAsync(db, rows.Select(r => r.CreatedByUserId), ct);
        var borrowers = await BorrowersOfLoansAsync(db, rows.Select(r => r.LoanId), ct);
        var money = rows.Select(r =>
        {
            var (account, name) = borrowers.GetValueOrDefault(r.LoanId, ("", ""));
            return new ActivityMoney(r.LoanTransactionId, business.ToBusinessTime(r.CreatedAtUtc), r.CreatedByUserId, users.GetValueOrDefault(r.CreatedByUserId, $"User {r.CreatedByUserId}"),
                account, name, r.LoanId, r.LoanNumber, r.TransactionType, r.Source, r.EffectiveDate, r.PrincipalChange, r.InterestChange, r.LateFeeChange, r.Note);
        });

        var ordered = (sort == ActivitySort.Borrower
            ? money.OrderBy(m => m.AccountNumber, StringComparer.Ordinal).ThenBy(m => m.WhenLocal).ThenBy(m => m.TransactionId)
            : money.OrderBy(m => m.UserName, StringComparer.Ordinal).ThenBy(m => m.UserId).ThenBy(m => m.WhenLocal).ThenBy(m => m.TransactionId)).ToList();

        var lines = ordered.GroupBy(m => (m.UserId, m.UserName))
            .Select(g => new ActivityUserLine(g.Key.UserId, g.Key.UserName, g.Count(), g.Select(m => m.AccountNumber).Distinct().Count(),
                g.Sum(m => m.Principal), g.Sum(m => m.Interest), g.Sum(m => m.LateFees)))
            .OrderBy(u => u.UserName, StringComparer.Ordinal).ToList();
        return new UserActivityReport(ActivityReportKind.Financial, day, startLocal, endLocal, inProgress, sort, lines, [], ordered);
    }

    // ---- Everything else: the audit log -------------------------------------------------------------------------------

    private sealed record Raw(DateTime OccurredAtUtc, int UserId, string Entity, string RecordKey, string Action, string? FieldName, string? OldValue, string? NewValue);

    /// <summary>One save's changes to one record (or, for permission rows, to one user's or template's permissions).</summary>
    private sealed record Group(DateTime OccurredAtUtc, int UserId, string Entity, string Key, string Action, List<Raw> Rows);

    private async Task<UserActivityReport> AuditedAsync(
        SlsDbContext db, PermissionSet set, ActivityReportKind kind, DateOnly day, DateTime startLocal, DateTime endLocal, DateTime from, DateTime to,
        bool inProgress, ActivitySort sort, CancellationToken ct)
    {
        // The audit log names tables; the rules above name entities.
        var entityOfTable = db.Model.GetEntityTypes().Where(t => t.GetTableName() is not null)
            .GroupBy(t => t.GetTableName()!).ToDictionary(g => g.Key, g => g.First().ClrType.Name);
        var inScope = entityOfTable.Where(t => EntityInScope(kind, t.Value)).Select(t => t.Key).ToList();

        var logs = await db.AuditLogs.AsNoTracking()
            .Where(a => a.OccurredAtUtc > from && a.OccurredAtUtc <= to && a.UserId != AppUser.SystemUserId && a.Action != AuditActions.Reveal
                        && inScope.Contains(a.TableName))
            .Select(a => new Raw(a.OccurredAtUtc, a.UserId, a.TableName, a.RecordKey, a.Action, a.FieldName, a.OldValue, a.NewValue))
            .ToListAsync(ct);

        var groups = logs
            .Select(r => r with { Entity = entityOfTable[r.Entity] })
            .Where(r => FieldInScope(kind, r.Entity, r.FieldName))
            .GroupBy(r => PermissionRowEntities.Contains(r.Entity)
                ? (r.OccurredAtUtc, r.UserId, r.Entity, Key: r.RecordKey.Split('|')[0], Action: AuditActions.Update)
                : (r.OccurredAtUtc, r.UserId, r.Entity, Key: r.RecordKey, Action: r.Action))
            .Select(g => new Group(g.Key.OccurredAtUtc, g.Key.UserId, g.Key.Entity, g.Key.Key, g.Key.Action, g.ToList()))
            // A save that only touched fields left out of this report (a payment moving a loan's balance) isn't a change here.
            .Where(g => g.Action != AuditActions.Update || g.Rows.Any(r => r.FieldName is not null))
            .Where(g => kind != ActivityReportKind.Control || CanSeeControlEntity(set, g.Entity))
            .ToList();

        var users = await UserNamesAsync(db, groups.Select(g => g.UserId), ct);
        var links = await LinksAsync(db, groups, ct);
        var loanIds = links.Values.Select(l => l.LoanId).OfType<int>().Distinct().ToList();
        var loanNumbers = await db.Loans.AsNoTracking().Where(l => loanIds.Contains(l.LoanId)).ToDictionaryAsync(l => l.LoanId, l => l.LoanNumber, ct);
        var loanBorrowers = await BorrowerPersonOfLoansAsync(db, loanIds, ct);
        var personIds = links.Values.Select(l => l.PersonId).OfType<int>().Concat(loanBorrowers.Values).Distinct().ToList();
        var people = await db.People.AsNoTracking().Where(p => personIds.Contains(p.PersonId))
            .Select(p => new { p.PersonId, p.AccountNumber, p.FirstName, p.LastName }).ToDictionaryAsync(p => p.PersonId, ct);
        var names = await SubjectNamesAsync(db, groups, ct);

        var changes = new List<ActivityChange>();
        foreach (var g in groups)
        {
            links.TryGetValue((g.Entity, g.Key), out var link);
            int? loanId = link.LoanId, personId = link.PersonId;
            if (personId is null && loanId is { } l && loanBorrowers.TryGetValue(l, out var borrower)) personId = borrower;
            var account = personId is { } pid && people.TryGetValue(pid, out var p) ? p : null;

            changes.Add(new ActivityChange(
                business.ToBusinessTime(g.OccurredAtUtc), g.UserId, users.GetValueOrDefault(g.UserId, $"User {g.UserId}"), g.Action, KindName(g.Entity),
                Subject(g, names, loanId is { } li ? loanNumbers.GetValueOrDefault(li) : null, account?.AccountNumber),
                account?.AccountNumber, account is null ? null : $"{account.FirstName} {account.LastName}",
                loanId, loanId is { } id ? loanNumbers.GetValueOrDefault(id) : null, FieldsOf(g)));
        }

        var ordered = (sort switch
        {
            ActivitySort.Borrower => changes.OrderBy(c => c.AccountNumber is null).ThenBy(c => c.AccountNumber, StringComparer.Ordinal)
                .ThenBy(c => c.LoanNumber, StringComparer.Ordinal).ThenBy(c => c.WhenLocal).ThenBy(c => c.UserName, StringComparer.Ordinal),
            ActivitySort.Record => changes.OrderBy(c => c.Kind, StringComparer.Ordinal).ThenBy(c => c.Subject, StringComparer.Ordinal)
                .ThenBy(c => c.WhenLocal).ThenBy(c => c.UserName, StringComparer.Ordinal),
            _ => changes.OrderBy(c => c.UserName, StringComparer.Ordinal).ThenBy(c => c.UserId).ThenBy(c => c.WhenLocal).ThenBy(c => c.Kind, StringComparer.Ordinal),
        }).ToList();

        var lines = ordered.GroupBy(c => (c.UserId, c.UserName))
            .Select(g => new ActivityUserLine(g.Key.UserId, g.Key.UserName, g.Count(), g.Select(c => c.AccountNumber).OfType<string>().Distinct().Count(), 0, 0, 0))
            .OrderBy(u => u.UserName, StringComparer.Ordinal).ToList();
        return new UserActivityReport(kind, day, startLocal, endLocal, inProgress, sort, lines, ordered, []);
    }

    /// <summary>Which tables the report reads (the cheap, first cut, done in SQL).</summary>
    private static bool EntityInScope(ActivityReportKind kind, string entity) => kind switch
    {
        ActivityReportKind.Demographic => DemographicEntities.Contains(entity),
        ActivityReportKind.Control => ControlEntities.Contains(entity),
        ActivityReportKind.Security => SecurityEntities.Contains(entity),
        _ => !DemographicEntities.Contains(entity) && !ControlEntities.Contains(entity) && !SecurityEntities.Contains(entity) && !LeftOutOfOther.Contains(entity),
    };

    /// <summary>Fields left out of a report even though their record is in it.</summary>
    private static bool FieldInScope(ActivityReportKind kind, string entity, string? field)
    {
        if (kind != ActivityReportKind.Other || field is null) return true;
        if (entity == nameof(Loan) && FieldCatalog.IsJobMaintained(entity, field)) return false;       // payments moved it: the financial report has it
        if (entity == nameof(LoanDelinquencyAction) && field == nameof(LoanDelinquencyAction.Notes)) return false; // commentary, not a change
        return true;
    }

    // ---- Who and what a change was about -----------------------------------------------------------------------------

    private readonly record struct Link(int? LoanId, int? PersonId);

    /// <summary>The loan and/or person each changed record belongs to. Rows that no longer exist (deleted) fall back to the ids the audit recorded.</summary>
    private static async Task<Dictionary<(string Entity, string Key), Link>> LinksAsync(SlsDbContext db, List<Group> groups, CancellationToken ct)
    {
        var links = new Dictionary<(string, string), Link>();
        List<int> Keys(string entity) => groups.Where(g => g.Entity == entity).Select(g => int.TryParse(g.Key, out var k) ? k : (int?)null).OfType<int>().Distinct().ToList();
        void Add(string entity, int key, int? loan, int? person) => links[(entity, key.ToString(CultureInfo.InvariantCulture))] = new Link(loan, person);

        foreach (var k in Keys(nameof(Person))) Add(nameof(Person), k, null, k);
        foreach (var k in Keys(nameof(Loan))) Add(nameof(Loan), k, k, null);

        var addresses = Keys(nameof(PersonAddress));
        foreach (var x in await db.PersonAddresses.AsNoTracking().Where(a => addresses.Contains(a.PersonAddressId)).Select(a => new { a.PersonAddressId, a.PersonId }).ToListAsync(ct))
            Add(nameof(PersonAddress), x.PersonAddressId, null, x.PersonId);
        var phones = Keys(nameof(PersonPhone));
        foreach (var x in await db.PersonPhones.AsNoTracking().Where(a => phones.Contains(a.PersonPhoneId)).Select(a => new { a.PersonPhoneId, a.PersonId }).ToListAsync(ct))
            Add(nameof(PersonPhone), x.PersonPhoneId, null, x.PersonId);
        var parties = Keys(nameof(LoanParty));
        foreach (var x in await db.LoanParties.AsNoTracking().Where(a => parties.Contains(a.LoanPartyId)).Select(a => new { a.LoanPartyId, a.LoanId }).ToListAsync(ct))
            Add(nameof(LoanParty), x.LoanPartyId, x.LoanId, null);
        var terms = Keys(nameof(PaymentTerm));
        foreach (var x in await db.PaymentTerms.AsNoTracking().Where(a => terms.Contains(a.PaymentTermId)).Select(a => new { a.PaymentTermId, a.LoanId }).ToListAsync(ct))
            Add(nameof(PaymentTerm), x.PaymentTermId, x.LoanId, null);
        var actions = Keys(nameof(LoanDelinquencyAction));
        foreach (var x in await db.LoanDelinquencyActions.AsNoTracking().Where(a => actions.Contains(a.LoanDelinquencyActionId)).Select(a => new { a.LoanDelinquencyActionId, a.LoanId }).ToListAsync(ct))
            Add(nameof(LoanDelinquencyAction), x.LoanDelinquencyActionId, x.LoanId, null);
        var advices = Keys(nameof(CashNonCashAdvice));
        foreach (var x in await db.CashNonCashAdvices.AsNoTracking().Where(a => advices.Contains(a.CashNonCashAdviceId)).Select(a => new { a.CashNonCashAdviceId, a.LoanId }).ToListAsync(ct))
            Add(nameof(CashNonCashAdvice), x.CashNonCashAdviceId, x.LoanId, null);
        var letters = Keys(nameof(GeneratedLetter));
        foreach (var x in await db.GeneratedLetters.AsNoTracking().Where(a => letters.Contains(a.GeneratedLetterId)).Select(a => new { a.GeneratedLetterId, a.LoanId, a.PersonId }).ToListAsync(ct))
            Add(nameof(GeneratedLetter), x.GeneratedLetterId, x.LoanId, x.PersonId);
        var bills = Keys(nameof(BillingStatement));
        foreach (var x in await db.BillingStatements.AsNoTracking().Where(a => bills.Contains(a.BillingStatementId)).Select(a => new { a.BillingStatementId, a.PersonId }).ToListAsync(ct))
            Add(nameof(BillingStatement), x.BillingStatementId, null, x.PersonId);
        var disclosures = Keys(nameof(RepaymentDisclosure));
        foreach (var x in await db.RepaymentDisclosures.AsNoTracking().Where(a => disclosures.Contains(a.RepaymentDisclosureId)).Select(a => new { a.RepaymentDisclosureId, a.PersonId }).ToListAsync(ct))
            Add(nameof(RepaymentDisclosure), x.RepaymentDisclosureId, null, x.PersonId);
        var billingGroups = Keys(nameof(BillingGroup));
        foreach (var x in await db.BillingGroups.AsNoTracking().Where(a => billingGroups.Contains(a.BillingGroupId)).Select(a => new { a.BillingGroupId, a.PersonId }).ToListAsync(ct))
            Add(nameof(BillingGroup), x.BillingGroupId, null, x.PersonId);

        // A deleted row, or a new one whose parent isn't known any other way: the ids it was saved with.
        foreach (var g in groups)
        {
            if (links.ContainsKey((g.Entity, g.Key))) continue;
            int? Field(string name) => g.Rows.Where(r => r.FieldName == name)
                .Select(r => int.TryParse(r.NewValue ?? r.OldValue, out var v) ? v : (int?)null).FirstOrDefault();
            var loan = Field(nameof(Loan.LoanId));
            var person = Field(nameof(Person.PersonId));
            if (loan is not null || person is not null) links[(g.Entity, g.Key)] = new Link(loan, person);
        }
        return links;
    }

    private static async Task<Dictionary<int, (string Account, string Name)>> BorrowersOfLoansAsync(SlsDbContext db, IEnumerable<int> loanIds, CancellationToken ct)
    {
        var ids = loanIds.Distinct().ToList();
        var rows = await db.LoanParties.AsNoTracking().Where(p => ids.Contains(p.LoanId) && p.Role == PartyRoles.Borrower)
            .Select(p => new { p.LoanId, p.Person.AccountNumber, p.Person.FirstName, p.Person.LastName }).ToListAsync(ct);
        return rows.GroupBy(r => r.LoanId).ToDictionary(g => g.Key, g => (g.First().AccountNumber, $"{g.First().FirstName} {g.First().LastName}"));
    }

    private static async Task<Dictionary<int, int>> BorrowerPersonOfLoansAsync(SlsDbContext db, List<int> loanIds, CancellationToken ct) =>
        (await db.LoanParties.AsNoTracking().Where(p => loanIds.Contains(p.LoanId) && p.Role == PartyRoles.Borrower)
            .Select(p => new { p.LoanId, p.PersonId }).ToListAsync(ct))
        .GroupBy(p => p.LoanId).ToDictionary(g => g.Key, g => g.First().PersonId);

    private static async Task<Dictionary<int, string>> UserNamesAsync(SlsDbContext db, IEnumerable<int> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        return await db.AppUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
    }

    /// <summary>Readable names for the records the control and security reports are about, where the row still exists.</summary>
    private static async Task<Dictionary<(string Entity, string Key), string>> SubjectNamesAsync(SlsDbContext db, List<Group> groups, CancellationToken ct)
    {
        var names = new Dictionary<(string, string), string>();
        List<string> Keys(string entity) => groups.Where(g => g.Entity == entity).Select(g => g.Key).Distinct().ToList();
        List<int> IntKeys(string entity) => Keys(entity).Select(k => int.TryParse(k, out var v) ? v : (int?)null).OfType<int>().ToList();

        var lenders = IntKeys(nameof(Lender));
        foreach (var l in await db.Lenders.AsNoTracking().Where(l => lenders.Contains(l.LenderId)).Select(l => new { l.LenderId, l.LenderCode, l.LenderName }).ToListAsync(ct))
            names[(nameof(Lender), l.LenderId.ToString(CultureInfo.InvariantCulture))] = $"{l.LenderCode} — {l.LenderName}";
        var steps = IntKeys(nameof(LoanProgramDelinquencyStep));
        foreach (var s in await db.LoanProgramDelinquencySteps.AsNoTracking().Where(s => steps.Contains(s.DelinquencyStepId))
                     .Select(s => new { s.DelinquencyStepId, s.LoanTypeCode, s.DaysLate, s.ActionCode }).ToListAsync(ct))
            names[(nameof(LoanProgramDelinquencyStep), s.DelinquencyStepId.ToString(CultureInfo.InvariantCulture))] = $"{s.LoanTypeCode} · {s.DaysLate} days late · {s.ActionCode}";
        var schedules = Keys(nameof(VariableRateSchedule)).Select(k => Guid.TryParse(k, out var v) ? v : (Guid?)null).OfType<Guid>().ToList();
        foreach (var s in await db.VariableRateSchedules.AsNoTracking().Where(s => schedules.Contains(s.VariableRateScheduleId)).Select(s => new { s.VariableRateScheduleId, s.Label }).ToListAsync(ct))
            names[(nameof(VariableRateSchedule), s.VariableRateScheduleId.ToString())] = s.Label;
        var messages = IntKeys(nameof(BillMessage));
        foreach (var m in await db.BillMessages.AsNoTracking().Where(m => messages.Contains(m.BillMessageId)).Select(m => new { m.BillMessageId, m.Title }).ToListAsync(ct))
            names[(nameof(BillMessage), m.BillMessageId.ToString(CultureInfo.InvariantCulture))] = m.Title;
        var groupIds = IntKeys(nameof(BillingGroup));
        foreach (var b in await db.BillingGroups.AsNoTracking().Where(b => groupIds.Contains(b.BillingGroupId)).Select(b => new { b.BillingGroupId, b.GroupNumber }).ToListAsync(ct))
            names[(nameof(BillingGroup), b.BillingGroupId.ToString(CultureInfo.InvariantCulture))] = $"Group {b.GroupNumber}";

        var userIds = IntKeys(nameof(AppUser)).Concat(Keys(nameof(UserFieldPermission)).Select(k => int.TryParse(k, out var v) ? v : (int?)null).OfType<int>()).Distinct().ToList();
        foreach (var u in await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId)).Select(u => new { u.UserId, u.DisplayName }).ToListAsync(ct))
        {
            names[(nameof(AppUser), u.UserId.ToString(CultureInfo.InvariantCulture))] = u.DisplayName;
            names[(nameof(UserFieldPermission), u.UserId.ToString(CultureInfo.InvariantCulture))] = u.DisplayName;
        }
        var templates = IntKeys(nameof(PermissionTemplate)).Concat(IntKeys(nameof(PermissionTemplateField))).Distinct().ToList();
        foreach (var t in await db.PermissionTemplates.AsNoTracking().Where(t => templates.Contains(t.PermissionTemplateId)).Select(t => new { t.PermissionTemplateId, t.Name }).ToListAsync(ct))
        {
            names[(nameof(PermissionTemplate), t.PermissionTemplateId.ToString(CultureInfo.InvariantCulture))] = t.Name;
            names[(nameof(PermissionTemplateField), t.PermissionTemplateId.ToString(CultureInfo.InvariantCulture))] = t.Name;
        }
        var clients = IntKeys(nameof(ApiClient));
        foreach (var c in await db.ApiClients.AsNoTracking().Where(c => clients.Contains(c.ApiClientId)).Select(c => new { c.ApiClientId, c.Name }).ToListAsync(ct))
            names[(nameof(ApiClient), c.ApiClientId.ToString(CultureInfo.InvariantCulture))] = c.Name;
        return names;
    }

    // ---- Wording ------------------------------------------------------------------------------------------------------

    public static string KindName(string entity) => entity switch
    {
        nameof(PersonAddress) => "Address",
        nameof(PersonPhone) => "Phone",
        nameof(LoanParty) => "Borrower / cosigner link",
        nameof(AppUser) => "User",
        nameof(UserFieldPermission) => "User's field permissions",
        nameof(PermissionTemplate) => "Permission template",
        nameof(PermissionTemplateField) => "Template's field permissions",
        nameof(ApiClient) => "API key",
        nameof(SystemSetting) => "System setting",
        nameof(EmailServerSetting) => "Email server",
        nameof(CorrespondenceTemplate) => "Bill / letter template",
        nameof(LoanProgramDelinquencyStep) => "Late schedule step",
        nameof(PaymentApplicationCode) => "Payment code",
        _ => FieldCatalog.Humanize(entity),
    };

    private static string Subject(Group g, Dictionary<(string Entity, string Key), string> names, string? loanNumber, string? account)
    {
        if (names.TryGetValue((g.Entity, g.Key), out var name)) return name;
        // A new or deleted row still has its values: a lender's name, a template's code, a setting's key.
        var fromValues = NameFields.Select(f => g.Rows.FirstOrDefault(r => r.FieldName == f) is { } row ? row.NewValue ?? row.OldValue : null).FirstOrDefault(v => v is not null);
        return g.Entity switch
        {
            nameof(Loan) => loanNumber is null ? $"Loan {g.Key}" : $"Loan {loanNumber}",
            nameof(Person) => account is null ? $"Person {g.Key}" : $"Account {account}",
            nameof(EmailServerSetting) => "Shared email server",
            nameof(LoanProgram) or nameof(SystemSetting) or nameof(CorrespondenceTemplate) or nameof(PaymentApplicationCode) => g.Key,
            _ => fromValues ?? (loanNumber is not null ? $"Loan {loanNumber} · #{g.Key}" : $"#{g.Key}"),
        };
    }

    private static List<ActivityField> FieldsOf(Group g)
    {
        if (PermissionRowEntities.Contains(g.Entity))
        {
            // Row key: owner id | entity | field. The audit row's own field is Access.
            return g.Rows.Select(r =>
            {
                var parts = r.RecordKey.Split('|');
                var label = parts.Length == 3 ? $"{FieldCatalog.Humanize(parts[1])} › {FieldCatalog.Humanize(parts[2])}" : r.RecordKey;
                return (Label: label, Row: r);
            })
            .OrderBy(x => x.Label, StringComparer.Ordinal)
            .Select(x => new ActivityField(x.Label, x.Row.Action == AuditActions.Insert ? "(none)" : x.Row.OldValue,
                x.Row.Action == AuditActions.Delete ? "(removed)" : x.Row.NewValue)).ToList();
        }
        return g.Rows.Where(r => r.FieldName is not null)
            .Select(r => new ActivityField(FieldCatalog.Humanize(r.FieldName!), r.OldValue, r.NewValue)).ToList();
    }

    // ---- Downloads ----------------------------------------------------------------------------------------------------

    public static string Money(decimal value) => value.ToString("#,##0.00;-#,##0.00", CultureInfo.InvariantCulture);

    public static string TypeName(string type) => type switch
    {
        TransactionTypes.Payment => "Payment",
        TransactionTypes.Reversal => "Reversal",
        TransactionTypes.Forgive => "Forgiveness",
        TransactionTypes.ForgiveReversal => "Forgiveness reversed",
        TransactionTypes.Recalc => "Recalculation",
        TransactionTypes.FeeWaive => "Late fee waived",
        TransactionTypes.LateFee => "Late fee",
        TransactionTypes.Adjust => "Adjustment",
        TransactionTypes.Interest => "Interest",
        TransactionTypes.Load => "Loan loaded",
        _ => type,
    };

    public static string SourceName(string? source) => source switch
    {
        PaymentSources.Ach => "ACH",
        PaymentSources.Check => "Check",
        PaymentSources.Other => "Other",
        _ => "",
    };

    /// <summary>One row per journal row (financial), or per changed field.</summary>
    public static byte[] Csv(UserActivityReport report) => report.Kind == ActivityReportKind.Financial
        ? ReportCsv.Build(
            ["Business day", "Time", "User", "Borrower account", "Borrower", "Loan number", "Type", "Source", "Effective date", "Principal change", "Interest change", "Late fee change", "Note"],
            report.Money.Select(m => new[]
            {
                ReportCsv.Day(report.Day), m.WhenLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), m.UserName, m.AccountNumber, m.BorrowerName, m.LoanNumber,
                TypeName(m.TransactionType), SourceName(m.Source), ReportCsv.Day(m.EffectiveDate), ReportCsv.Amount(m.Principal), ReportCsv.Amount(m.Interest), ReportCsv.Amount(m.LateFees), m.Note ?? "",
            }))
        : ReportCsv.Build(
            ["Business day", "Time", "User", "Borrower account", "Borrower", "Loan number", "Kind of record", "Record", "Action", "Field", "Old value", "New value"],
            report.Changes.SelectMany(c => (c.Fields.Count == 0 ? [new ActivityField("", null, null)] : c.Fields).Select(f => new[]
            {
                ReportCsv.Day(report.Day), c.WhenLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), c.UserName, c.AccountNumber ?? "", c.BorrowerName ?? "", c.LoanNumber ?? "",
                c.Kind, c.Subject, ActionName(c.Action), f.Field, f.OldValue ?? "", f.NewValue ?? "",
            })));
}
