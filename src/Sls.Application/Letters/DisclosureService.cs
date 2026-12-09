using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sls.Application.Billing;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Letters;

/// <param name="Made">Disclosures saved (or, on a dry run, that would be).</param>
/// <param name="Problems">Disclosures that couldn't be made, and why. The next run tries them again.</param>
public sealed record DisclosureRunSummary(DateOnly RunDate, bool DryRun, IReadOnlyList<DisclosureMade> Made, IReadOnlyList<string> Problems, string? PrintFolder,
    IReadOnlyList<string>? Waiting = null)
{
    /// <summary>Deferred loans with no payment terms for repayment yet: left for a later night. Not a problem.</summary>
    public IReadOnlyList<string> WaitingForTerms { get; } = Waiting ?? [];
}

/// <summary>A disclosure that can't be made yet only because it's too early (a deferred loan with no terms for repayment): the run notes it and tries again.</summary>
internal sealed class WaitingForTermsException(string message) : ValidationException(message);

public sealed record DisclosureMade(int? RepaymentDisclosureId, string Reason, string AccountNumber, int? BillingGroupId, byte? GroupNumber, IReadOnlyList<string> LoanNumbers,
    decimal AmountFinanced, decimal AnnualPercentageRate, string Status, string? HeldReason);

public sealed record DisclosureSearch(string? AccountNumber, string? LoanNumber, int? LenderId, DateOnly? From, DateOnly? To, string? Status);

/// <param name="AskedOn">When it was asked for (a staff request) or made (by the run).</param>
public sealed record DisclosureSummary(int RepaymentDisclosureId, string AccountNumber, string BorrowerName, string LenderName, int? BillingGroupId, byte? GroupNumber,
    string Reason, DateOnly AskedOn, DateOnly? DisclosureDate, decimal? AmountFinanced, decimal? AnnualPercentageRate, string Status, string? HeldReason,
    string LoanNumbers, byte[] RowVersion);

/// <summary>
/// The Loan Repayment Disclosure (Q-89; docs/02-data-model.md "RepaymentDisclosure"): the nightly letter run, staff requests and
/// the Repayment Disclosures page. One disclosure covers a borrower's loans with one lender: a billing group's loans, or the new
/// loans loaded since the last run, or one loan. Its figures are worked out by the payoff check as of the day it's made.
/// </summary>
public class DisclosureService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances,
    BusinessClock business, IConfiguration configuration, IPrintFileStore printFiles)
{
    /// <summary>Where READY disclosures are written for staff to print (Q-48). Not set: they're kept in the database only.</summary>
    public const string PrintFolderSetting = "Letters:PrintFolder";
    public const int MaxResults = 500;

    public string? PrintFolder => configuration[PrintFolderSetting] is { Length: > 0 } folder ? folder : null;

    // ---- The nightly run -------------------------------------------------------------------------------------

    /// <summary>
    /// Makes every disclosure that's waiting: staff requests, then loans whose saved terms are marked PENDING (new loans and
    /// changed terms). Their pending terms are then marked SENT. Safe to rerun. Each disclosure is saved on its own.
    /// </summary>
    public async Task<DisclosureRunSummary> RunAsync(DateOnly runDate, bool dryRun, CancellationToken ct = default)
    {
        List<Unit> units;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            units = await FindDueAsync(db, ct);

        var made = new List<DisclosureMade>();
        var problems = new List<string>();
        var waiting = new List<string>();
        foreach (var unit in units)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            try
            {
                var built = await BuildAsync(db, unit, runDate, ct);
                if (!dryRun) await SaveAsync(db, built, unit, ct);
                else built.Disclosure.PdfContent = Fill(built);
                var d = built.Disclosure;
                made.Add(new DisclosureMade(dryRun ? null : d.RepaymentDisclosureId, d.Reason, built.Person.AccountNumber, d.BillingGroupId,
                    await db.BillingGroups.Where(g => g.BillingGroupId == d.BillingGroupId).Select(g => (byte?)g.GroupNumber).SingleOrDefaultAsync(ct),
                    built.Loans.Select(l => l.LoanNumber).ToList(), d.AmountFinanced ?? 0m, d.AnnualPercentageRate ?? 0m, d.Status, d.HeldReason));
            }
            catch (WaitingForTermsException ex)
            {
                waiting.Add($"Loan(s) {string.Join(", ", unit.LoanNumbers)}: {ex.Message}");
            }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException or ArgumentException or IOException)
            {
                problems.Add($"Loan(s) {string.Join(", ", unit.LoanNumbers)}: {(ex is DbUpdateException ? "changed by someone else during the run" : ex.Message)}");
            }
        }
        return new DisclosureRunSummary(runDate, dryRun, made, problems, PrintFolder, waiting);
    }

    /// <summary>One disclosure to make: its loans, why, and the staff request it fills in (if any).</summary>
    private sealed record Unit(List<int> LoanIds, List<string> LoanNumbers, int? BillingGroupId, string Reason, int? RequestId);

    private static async Task<List<Unit>> FindDueAsync(SlsDbContext db, CancellationToken ct)
    {
        var requests = await db.RepaymentDisclosures.AsNoTracking().Where(d => d.Status == DisclosurePrintStatuses.Requested)
            .OrderBy(d => d.RepaymentDisclosureId).Select(d => new { d.RepaymentDisclosureId, d.RequestedLoanId }).ToListAsync(ct);
        var pending = await db.PaymentTerms.AsNoTracking()
            .Where(t => t.DisclosureStatus == DisclosureStatuses.Pending && (t.Loan.LoanStatus == LoanStatuses.Active || t.Loan.LoanStatus == LoanStatuses.Deferred))
            .Select(t => t.LoanId).Distinct().ToListAsync(ct);
        var wanted = pending.Concat(requests.Where(r => r.RequestedLoanId != null).Select(r => r.RequestedLoanId!.Value)).Distinct().ToList();

        var loans = await db.Loans.AsNoTracking().Where(l => wanted.Contains(l.LoanId))
            .Select(l => new
            {
                l.LoanId, l.LoanNumber, l.LenderId, BillingGroupId = l.LoanStatus == LoanStatuses.Deferred ? null : l.BillingGroupId, l.LoanOpenDate, Template = l.Program.DisclosureTemplateCode ?? "", // a deferred loan is disclosed on its own (pending terms, R-77)
                Borrower = l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => p.PersonId).FirstOrDefault(),
            }).ToDictionaryAsync(l => l.LoanId, ct);
        var groupIds = loans.Values.Where(l => l.BillingGroupId != null).Select(l => l.BillingGroupId!.Value).Distinct().ToList();
        var groupLoans = (await db.Loans.AsNoTracking()
                .Where(l => l.BillingGroupId != null && groupIds.Contains(l.BillingGroupId.Value) && l.LoanStatus == LoanStatuses.Active)
                .OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber)
                .Select(l => new { l.LoanId, l.LoanNumber, Group = l.BillingGroupId!.Value, Template = l.Program.DisclosureTemplateCode ?? "" }).ToListAsync(ct))
            .ToLookup(l => (l.Group, l.Template));
        var disclosedBefore = (await db.RepaymentDisclosureLoans.AsNoTracking().Where(r => pending.Contains(r.LoanId))
            .Select(r => r.LoanId).Distinct().ToListAsync(ct)).ToHashSet();

        var units = new List<Unit>();
        var covered = new HashSet<int>();
        // Loans share a disclosure only if their programs use the same template (2026-11-17), so a group is split by template.
        Unit ForGroup(int group, string template, string reason, int? requestId)
        {
            var members = groupLoans[(group, template)].ToList();
            return new Unit(members.Select(m => m.LoanId).ToList(), members.Select(m => m.LoanNumber).ToList(), group, reason, requestId);
        }

        // Staff requests: the loan's billing group (the loans that use its template), or just the loan.
        foreach (var r in requests)
        {
            var unit = r.RequestedLoanId is { } id && loans.TryGetValue(id, out var loan)
                ? loan.BillingGroupId is { } g && groupLoans[(g, loan.Template)].Any() ? ForGroup(g, loan.Template, DisclosureReasons.Request, r.RepaymentDisclosureId)
                    : new Unit([loan.LoanId], [loan.LoanNumber], null, DisclosureReasons.Request, r.RepaymentDisclosureId)
                : new Unit([], [], null, DisclosureReasons.Request, r.RepaymentDisclosureId);
            units.Add(unit);
            covered.UnionWith(unit.LoanIds);
        }

        // Changed terms (or new loans) in a billing group: one disclosure for the group's loans on each template.
        foreach (var (group, template) in pending.Where(id => !covered.Contains(id) && loans[id].BillingGroupId != null)
                     .Select(id => (loans[id].BillingGroupId!.Value, loans[id].Template)).Distinct())
        {
            var unit = ForGroup(group, template, DisclosureReasons.Terms, null);
            if (unit.LoanIds.All(id => pending.Contains(id) && !disclosedBefore.Contains(id))) unit = unit with { Reason = DisclosureReasons.NewLoans };
            units.Add(unit);
            covered.UnionWith(unit.LoanIds);
        }

        // Loans not in a group: new ones for the same borrower and lender share one (up to 16 a page set); changed terms, one each.
        var ungrouped = pending.Where(id => !covered.Contains(id) && loans[id].BillingGroupId == null).Select(id => loans[id])
            .OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).ToList();
        foreach (var batch in ungrouped.Where(l => !disclosedBefore.Contains(l.LoanId)).GroupBy(l => (l.Borrower, l.LenderId, l.Template)))
            foreach (var chunk in batch.Chunk(DisclosureRules.MaxLoans))
                units.Add(new Unit(chunk.Select(l => l.LoanId).ToList(), chunk.Select(l => l.LoanNumber).ToList(), null, DisclosureReasons.NewLoans, null));
        foreach (var l in ungrouped.Where(l => disclosedBefore.Contains(l.LoanId)))
            units.Add(new Unit([l.LoanId], [l.LoanNumber], null, DisclosureReasons.Terms, null));
        return units;
    }

    // ---- Staff: asking for one, the Repayment Disclosures page ------------------------------------------------

    /// <summary>
    /// Asks for a disclosure on a loan (Q-68, Q-70, Q-71): saved as REQUESTED; tonight's run makes it for the loan's billing
    /// group, or the loan alone. Needs Add on Repayment Disclosure.
    /// </summary>
    public async Task<int> RequestAsync(int loanId, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(RepaymentDisclosure))) throw new FieldPermissionException(["add Repayment Disclosure records"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Where(l => l.LoanId == loanId)
            .Select(l => new { l.LoanStatus, l.LenderId, l.BillingGroupId, Borrower = l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => (int?)p.PersonId).FirstOrDefault() })
            .SingleOrDefaultAsync(ct) ?? throw new ValidationException("That loan isn't on file.");
        if (loan.LoanStatus != LoanStatuses.Active) throw new ValidationException("Only an active loan gets a repayment disclosure.");
        if (loan.Borrower is not { } borrower) throw new ValidationException("This loan has no borrower.");

        var groupLoans = loan.BillingGroupId is { } g ? await db.Loans.Where(l => l.BillingGroupId == g).Select(l => l.LoanId).ToListAsync(ct) : [loanId];
        if (await db.RepaymentDisclosures.AnyAsync(d => d.Status == DisclosurePrintStatuses.Requested && d.RequestedLoanId != null
                && groupLoans.Contains(d.RequestedLoanId.Value), ct))
            throw new ValidationException(loan.BillingGroupId is null
                ? "A repayment disclosure has already been asked for on this loan. Tonight's run makes it."
                : "A repayment disclosure has already been asked for on this loan's billing group. Tonight's run makes it.");

        var request = new RepaymentDisclosure
        {
            PersonId = borrower, LenderId = loan.LenderId, BillingGroupId = loan.BillingGroupId, Reason = DisclosureReasons.Request,
            RequestedLoanId = loanId, Status = DisclosurePrintStatuses.Requested,
        };
        db.RepaymentDisclosures.Add(request);
        await EntityEditing.SaveAsync(db, ct);
        return request.RepaymentDisclosureId;
    }

    public async Task<List<DisclosureSummary>> SearchAsync(DisclosureSearch s, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.RepaymentDisclosures.AsNoTracking();
        if (Trim(s.AccountNumber) is { } account) query = query.Where(d => d.Person.AccountNumber == account);
        if (Trim(s.LoanNumber) is { } loan)
        {
            var ids = db.Loans.Where(l => l.LoanNumber == loan).Select(l => (int?)l.LoanId);
            query = query.Where(d => d.Loans.Any(l => l.Loan.LoanNumber == loan) || ids.Contains(d.RequestedLoanId));
        }
        if (s.LenderId is { } lender) query = query.Where(d => d.LenderId == lender);
        if (s.From is { } from) query = query.Where(d => (d.DisclosureDate ?? DateOnly.MaxValue) >= from);
        if (s.To is { } to) query = query.Where(d => (d.DisclosureDate ?? DateOnly.MinValue) <= to || d.DisclosureDate == null);
        if (Trim(s.Status) is { } status) query = query.Where(d => d.Status == status);
        var rows = await query.OrderByDescending(d => d.RepaymentDisclosureId).Take(MaxResults)
            .Select(d => new
            {
                d.RepaymentDisclosureId, d.Person.AccountNumber, Name = d.Person.FirstName + " " + d.Person.LastName, d.Lender.LenderName, d.BillingGroupId,
                GroupNumber = d.BillingGroup == null ? (byte?)null : d.BillingGroup.GroupNumber,
                d.Reason, d.CreatedAtUtc, d.DisclosureDate, d.AmountFinanced, d.AnnualPercentageRate, d.Status, d.HeldReason, d.RowVersion,
                Loans = d.Loans.OrderBy(l => l.Sequence).Select(l => l.Loan.LoanNumber).ToList(),
                Requested = db.Loans.Where(l => l.LoanId == d.RequestedLoanId).Select(l => l.LoanNumber).FirstOrDefault(),
            }).ToListAsync(ct);
        return rows.Select(r => new DisclosureSummary(r.RepaymentDisclosureId, r.AccountNumber, r.Name, r.LenderName, r.BillingGroupId, r.GroupNumber, r.Reason,
            DateOnly.FromDateTime(business.ToBusinessTime(r.CreatedAtUtc)), r.DisclosureDate, r.AmountFinanced, r.AnnualPercentageRate, r.Status, r.HeldReason,
            r.Loans.Count > 0 ? string.Join(", ", r.Loans) : r.Requested ?? "", r.RowVersion)).ToList();
    }

    /// <summary>The disclosure's PDF, exactly as it was made. Needs view access to it.</summary>
    public async Task<byte[]> PdfAsync(int disclosureId, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanView(nameof(RepaymentDisclosure), nameof(RepaymentDisclosure.PdfContent)))
            throw new FieldPermissionException(["view Repayment Disclosure › Pdf Content"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.RepaymentDisclosures.Where(d => d.RepaymentDisclosureId == disclosureId).Select(d => d.PdfContent).SingleOrDefaultAsync(ct)
            ?? throw new ValidationException("This disclosure hasn't been made yet.");
    }

    /// <summary>Marks a disclosure printed or mailed (or back to ready). A requested or held one can't be marked.</summary>
    public async Task SetStatusAsync(int disclosureId, byte[] rowVersion, string status, CancellationToken ct = default)
    {
        if (status is not (DisclosurePrintStatuses.Ready or DisclosurePrintStatuses.Printed or DisclosurePrintStatuses.Mailed))
            throw new ValidationException("Choose ready, printed or mailed.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var disclosure = await db.RepaymentDisclosures.SingleOrDefaultAsync(d => d.RepaymentDisclosureId == disclosureId, ct)
            ?? throw new ValidationException("This disclosure isn't on file.");
        if (disclosure.Status == DisclosurePrintStatuses.Requested) throw new ValidationException("This disclosure hasn't been made yet. Tonight's run makes it.");
        if (disclosure.Status == DisclosurePrintStatuses.Held)
            throw new ValidationException("This disclosure is held. Fix the borrower's address, then ask for a new one on the Loans page.");
        db.Entry(disclosure).Property(d => d.RowVersion).OriginalValue = rowVersion;
        disclosure.Status = status;
        await EntityEditing.SaveAsync(db, ct); // the guard checks Update on the status
    }

    // ---- Working out one disclosure ---------------------------------------------------------------------------

    private sealed record LoanPlan(Loan Loan, RepaymentDisclosureLoan Row, IReadOnlyList<PayoffCalculator.Made> Payments, DateOnly FirstInterestDay);

    private sealed record Built(RepaymentDisclosure Disclosure, List<Loan> Loans, List<LoanPlan> Plans, Person Person, PersonAddress? Address,
        Lender Lender, byte[] Template, int TemplatePages);

    private static async Task<Built> BuildAsync(SlsDbContext db, Unit unit, DateOnly runDate, CancellationToken ct)
    {
        var loans = await db.Loans.AsNoTracking().Include(l => l.Program).Include(l => l.PaymentTerms).Include(l => l.Deferments).Include(l => l.VariableRateSchedule)
            .AsSplitQuery() // three collections at once would otherwise be one big joined query (and Entity Framework's warning in the job's output)
            .Where(l => unit.LoanIds.Contains(l.LoanId) && (l.LoanStatus == LoanStatuses.Active || l.LoanStatus == LoanStatuses.Deferred)).ToListAsync(ct);
        loans = loans.OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).ToList();
        if (loans.Count == 0) throw new ValidationException("None of the disclosure's loans are active.");
        if (loans.Count > DisclosureRules.MaxLoans) throw new ValidationException($"A disclosure holds at most {DisclosureRules.MaxLoans} loans.");

        var lender = await db.Lenders.AsNoTracking().SingleAsync(l => l.LenderId == loans[0].LenderId, ct);
        // The template is the loan program's (2026-11-17); the run only puts loans with the same template together.
        var templateCodes = loans.Select(l => l.Program.DisclosureTemplateCode).Distinct().ToList();
        if (templateCodes.Count > 1) throw new ValidationException("A disclosure's loans must all use the same repayment disclosure template.");
        var program = loans[0].Program;
        if (templateCodes[0] is not { } templateCode)
            throw new ValidationException($"Loan program {program.LoanTypeCode} needs a repayment disclosure template (Loan Programs page, Repayment disclosure section).");
        var template = await db.CorrespondenceTemplates.AsNoTracking()
            .SingleOrDefaultAsync(t => t.TemplateCode == templateCode && t.Channel == CorrespondenceChannels.Letter && t.IsActive, ct);
        if (template?.PdfTemplate is not { Length: > 0 } pdf)
            throw new ValidationException($"Loan program {program.LoanTypeCode}'s repayment disclosure template {templateCode} is missing, inactive, or has no PDF.");
        var pages = BillPdf.PageCount(pdf);
        if (loans.Count > DisclosureRules.LoansPerPage && pages < 2)
            throw new ValidationException($"Template {template.TemplateCode} has one page, so it can't list more than {DisclosureRules.LoansPerPage} loans.");

        var ids = loans.Select(l => l.LoanId).ToList();
        var borrowerIds = await db.LoanParties.AsNoTracking().Where(p => ids.Contains(p.LoanId) && p.Role == PartyRoles.Borrower)
            .Select(p => p.PersonId).Distinct().ToListAsync(ct);
        if (borrowerIds.Count != 1) throw new ValidationException("A disclosure's loans must all have the same borrower.");
        var person = await db.People.AsNoTracking().Include(p => p.Addresses).SingleAsync(p => p.PersonId == borrowerIds[0], ct);

        // Each loan's schedule, played forward by the payoff check as of today (02, "Payment schedule and payoff check").
        var plans = new List<LoanPlan>();
        byte sequence = 0;
        foreach (var loan in loans)
        {
            // A deferred loan is disclosed ahead of repayment (R-77): its pending terms, owed as projected to the day repayment starts.
            var deferred = loan.NextPaymentDueDate is null;
            // Terms saved before the deferment began are history, not the loan's repayment terms. With none after it, there's nothing to disclose yet.
            if (deferred && PendingTerms.FirstDue(loan, loan.PaymentTerms) is null)
                throw new WaitingForTermsException($"Loan {loan.LoanNumber} is deferred and has no payment terms for repayment yet. Its disclosure is made once they're saved on the Payment Terms page.");
            var nextDue = loan.NextPaymentDueDate ?? PendingTerms.FirstDue(loan, loan.PaymentTerms)!.Value;
            var start = TermPlan.StartFor(loan, deferred ? loan.RepaymentTriggerDate ?? runDate : runDate);
            var plan = TermPlan.Build(loan.PaymentTerms, nextDue, start, loan.CurrentInterestRate);
            // Late payments and unpaid fees since the terms were set can leave something owed after the last scheduled payment (Q-172):
            // it's added to the last payment, so the disclosure still shows what the borrower would pay in all.
            var outcome = plan.Outcome;
            if (!outcome.PaysOff)
            {
                if (outcome.Payments.Count == 0)
                    throw new ValidationException($"Loan {loan.LoanNumber} has no payments scheduled from {nextDue:yyyy-MM-dd}, but {start.Owed:C} is owed. "
                        + "Fix its terms on the Payment Terms page; saving them makes a new disclosure.");
                var last = outcome.Payments[^1];
                outcome = outcome with
                {
                    PaysOff = true, StillOwed = 0m,
                    Payments = [.. outcome.Payments.Take(outcome.Payments.Count - 1), last with { Amount = last.Amount + outcome.StillOwed }],
                };
            }
            var financed = start.Owed;
            var due = nextDue;
            while (!deferred && due < runDate) due = plan.Schedule.NextDueAfter(due);
            var figures = BillRules.FiguresFor(plan.Schedule, due, nextDue, deferred ? 0m : loan.PartialPaymentAmount, loan.AllFeesOwed);
            plans.Add(new LoanPlan(loan, new RepaymentDisclosureLoan
            {
                LoanId = loan.LoanId, Sequence = ++sequence, InterestRate = loan.CurrentInterestRate, PrincipalBalance = loan.PrincipalBalance,
                InterestAndFees = financed - loan.PrincipalBalance, AmountPastDue = figures.PastDue, TotalDue = figures.Total, PaymentDueDate = due,
                AmountFinanced = financed, TotalOfPayments = outcome.TotalOfPayments, FinanceCharge = outcome.TotalOfPayments - financed,
                AnnualPercentageRate = AprCalculator.Calculate(start.FirstInterestDay, financed, outcome.Payments),
            }, outcome.Payments, start.FirstInterestDay));
        }

        // All the loans together (Q-89): amounts added up, the APR of every payment together.
        var together = plans.SelectMany(p => p.Payments).GroupBy(p => p.Date).OrderBy(g => g.Key)
            .Select(g => new PayoffCalculator.Made(g.Key, g.Sum(p => p.Amount))).ToList();
        if (together.Count == 0) throw new ValidationException("Nothing is owed on these loans, so there's nothing to disclose.");

        var disclosure = unit.RequestId is { } requestId
            ? await db.RepaymentDisclosures.SingleAsync(d => d.RepaymentDisclosureId == requestId, ct)
            : new RepaymentDisclosure { Reason = unit.Reason };
        disclosure.PersonId = person.PersonId;
        disclosure.LenderId = lender.LenderId;
        disclosure.BillingGroupId = unit.BillingGroupId;
        disclosure.DisclosureDate = runDate;
        disclosure.TemplateCode = template.TemplateCode;
        disclosure.TemplateVersion = template.Version;
        disclosure.AmountPaidToBorrower = plans.Sum(p => p.Row.PrincipalBalance);
        disclosure.InitialFinanceCharges = plans.Sum(p => p.Row.InterestAndFees);
        disclosure.AmountFinanced = plans.Sum(p => p.Row.AmountFinanced);
        disclosure.TotalOfPayments = plans.Sum(p => p.Row.TotalOfPayments);
        disclosure.FinanceCharge = disclosure.TotalOfPayments - disclosure.AmountFinanced;
        disclosure.AnnualPercentageRate = AprCalculator.Calculate(plans.Min(p => p.FirstInterestDay), disclosure.AmountFinanced.Value, together);
        disclosure.NumberOfPayments = DisclosureRules.ScheduleTable(together.Select(p => (p.Date, p.Amount))).Sum(r => r.Count);
        disclosure.FirstPaymentDate = together[0].Date;
        disclosure.FinalPaymentDate = together[^1].Date;
        disclosure.Status = DisclosurePrintStatuses.Ready;
        disclosure.HeldReason = null;

        // The borrower's primary address, unless it's returned mail: then the disclosure is kept but held (as bills are, Q-98).
        var address = person.Addresses.FirstOrDefault(x => x.IsPrimary) ?? person.Addresses.FirstOrDefault();
        disclosure.PersonAddressId = address?.PersonAddressId;
        if (address is null) (disclosure.Status, disclosure.HeldReason) = (DisclosurePrintStatuses.Held, "The borrower has no address.");
        else if (address.ReturnedMailCode != ReturnedMailCodes.None)
            (disclosure.Status, disclosure.HeldReason) = (DisclosurePrintStatuses.Held, $"The borrower's address is marked {address.ReturnedMailCode.ToLowerInvariant()} mail.");

        return new Built(disclosure, loans, plans, person, address, lender, pdf, pages);
    }

    /// <summary>
    /// Saves the disclosure and its loans, marks the loans' pending terms SENT, then fills the PDF (it prints its own Document ID)
    /// and writes it to the print folder. One transaction, so a failure leaves the terms pending for the next run.
    /// </summary>
    private async Task SaveAsync(SlsDbContext db, Built built, Unit unit, CancellationToken ct)
    {
        var d = built.Disclosure;
        var ids = built.Loans.Select(l => l.LoanId).ToList();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        d.PdfContent = [];
        if (d.RepaymentDisclosureId == 0) db.RepaymentDisclosures.Add(d);
        foreach (var plan in built.Plans) d.Loans.Add(plan.Row);
        foreach (var term in await db.PaymentTerms.Where(t => ids.Contains(t.LoanId) && t.DisclosureStatus == DisclosureStatuses.Pending).ToListAsync(ct))
            term.DisclosureStatus = DisclosureStatuses.Sent;
        foreach (var loanId in ids) // the Timeline (Q-136)
            Servicing.LoanTimeline.Add(db, loanId, business.Today, LoanEventTypes.DisclosureSent, "Repayment disclosure sent");

        // The run is SYSTEM's (exempt from the guard); these cover a run started by a staff member's session, e.g. in tests.
        using (allowances.Allow(
                   new FieldKey(nameof(RepaymentDisclosure), FieldCatalog.CreateField), new FieldKey(nameof(RepaymentDisclosureLoan), FieldCatalog.CreateField),
                   new FieldKey(nameof(PaymentTerm), nameof(PaymentTerm.DisclosureStatus))))
        {
            await db.SaveChangesAsync(ct);
            d.PdfContent = Fill(built);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        await WriteToFolderAsync(db, built, ct);
    }

    private async Task WriteToFolderAsync(SlsDbContext db, Built built, CancellationToken ct)
    {
        var d = built.Disclosure;
        if (d.Status != DisclosurePrintStatuses.Ready || PrintFolder is not { } folder) return;
        try
        {
            var name = $"{d.DisclosureDate:yyyy-MM-dd}_{built.Lender.LenderCode}_{built.Person.AccountNumber}_{d.DocumentId}.pdf";
            await printFiles.WriteAsync(folder, name, d.PdfContent!, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            d.Status = DisclosurePrintStatuses.Held;
            d.HeldReason = "It couldn't be written to the print folder: " + ex.Message;
            await db.SaveChangesAsync(ct);
        }
    }

    // ---- Filling the template ---------------------------------------------------------------------------------

    /// <summary>Up to 8 loans: both pages. 9–16: both pages with loans 1–8, then page 2 again with loans 9–16.</summary>
    private static byte[] Fill(Built b)
    {
        var all = Enumerable.Range(0, b.TemplatePages).ToList();
        var first = Values(b);
        Rows(first, b, b.Plans.Take(DisclosureRules.LoansPerPage));
        if (b.Plans.Count <= DisclosureRules.LoansPerPage) return BillPdf.Fill(b.Template, [(first, all)]);
        var second = Values(b);
        Rows(second, b, b.Plans.Skip(DisclosureRules.LoansPerPage));
        return BillPdf.Fill(b.Template, [(first, all), (second, [1])]);
    }

    private static Dictionary<string, string?> Values(Built b)
    {
        var d = b.Disclosure;
        var name = BillingService.BorrowerName(b.Person);
        var id = $"{b.Person.AccountNumber}-{PartyRoles.Borrower}";
        var address = b.Address is { } a ? BillingService.AddressText(a.AddressLine1, a.AddressLine2, a.AddressLine3, a.City, a.StateProvince, a.PostalCode, a.CountryCode, null) : null;
        var l = b.Lender;
        var creditorAddress = l.AddressLine1 is not null
            ? BillingService.AddressText(l.AddressLine1, l.AddressLine2, l.AddressLine3, l.City, l.StateProvince, l.PostalCode, l.CountryCode, null)
            : BillingService.AddressText(l.PaymentAddressLine1, l.PaymentAddressLine2, l.PaymentAddressLine3, l.PaymentCity, l.PaymentStateProvince,
                l.PaymentPostalCode, l.PaymentCountryCode, null);

        var together = b.Plans.SelectMany(p => p.Payments).GroupBy(p => p.Date).Select(g => (Date: g.Key, Amount: g.Sum(p => p.Amount)));
        var schedule = DisclosureRules.ScheduleTable(together);
        var rates = b.Loans.Select(x => x.CurrentInterestRate).Distinct().ToList();
        var types = b.Loans.Select(x => x.RateType).Distinct().ToList();
        var programs = b.Loans.Select(x => x.Program).DistinctBy(p => p.LoanTypeCode).ToList();

        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["TILA.Borrower.Name"] = name, ["TILA.Borrower.Name.Page2"] = name,
            ["TILA.Borrower.Id"] = id, ["TILA.Borrower.Id.Page2"] = id,
            ["TILA.Borrower.Address"] = address, ["TILA.Borrower.Address.Page2"] = address,
            ["TILA.Creditor.Name"] = l.LenderName, ["TILA.Creditor.Address"] = creditorAddress,
            ["TILA.TotalLoanAmount"] = DisclosureRules.Money(d.AmountFinanced!.Value),
            ["TILA.InterestRate"] = rates.Count == 1 ? DisclosureRules.Rate(rates[0]) : "Varies – see page 2",
            ["TILA.FinanceCharge"] = DisclosureRules.Money(d.FinanceCharge!.Value),
            ["TILA.TotalOfPayments"] = DisclosureRules.Money(d.TotalOfPayments!.Value),
            ["TILA.Itemization.AmountPaidToBorrower"] = DisclosureRules.Money(d.AmountPaidToBorrower!.Value),
            ["TILA.Itemization.InitialFinanceCharges"] = DisclosureRules.Money(d.InitialFinanceCharges!.Value),
            ["TILA.AmountFinanced"] = DisclosureRules.Money(d.AmountFinanced.Value),
            ["TILA.Rate.Type"] = types.Count > 1 ? "Fixed and variable" : types[0] == RateTypes.Variable ? "Variable" : "Fixed",
            ["TILA.APR"] = $"{d.AnnualPercentageRate:0.000}%",
            ["TILA.Rate.Description"] = RateDescription(b.Loans, rates),
            ["TILA.Fees.Description"] = programs.Count == 1 ? DisclosureRules.LateFeeText(programs[0])
                : string.Join("\n", programs.Select(p => $"{p.LoanProgramName}: {DisclosureRules.LateFeeText(p)}")),
            ["TILA.Repayment.PaymentPeriod"] = DisclosureRules.PaymentPeriod(b.Plans.Select(p => p.Row.PaymentDueDate)),
            ["TILA.Repayment.LoanTerm"] = DisclosureRules.LoanTerm(d.FirstPaymentDate!.Value, d.FinalPaymentDate!.Value),
            ["TILA.Repayment.FirstPaymentDate"] = DisclosureRules.Date(d.FirstPaymentDate.Value),
            ["TILA.Repayment.AdditionalTerms"] = Join(programs.Select(p => p.DisclosureRepaymentTerms)),
            ["TILA.DisclosureDate.Page2"] = DisclosureRules.Date(d.DisclosureDate!.Value),
            ["TILA.Loans.AdditionalInformation"] = Join(programs.Select(p => p.DisclosureNotices)),
            ["TILA.Creditor.Phone"] = BillingService.Phone(l.BorrowerCallCenterPhone),
            ["TILA.Creditor.Website"] = l.Website,
            ["TILA.DocumentId"] = d.RepaymentDisclosureId == 0 ? null : d.DocumentId,
            // The totals cover every loan, on both copies of page 2.
            ["TILA.Loans.TotalBalance"] = DisclosureRules.Money(b.Plans.Sum(p => p.Row.PrincipalBalance)),
            ["TILA.Loans.TotalPastDue"] = DisclosureRules.Money(b.Plans.Sum(p => p.Row.AmountPastDue)),
            ["TILA.Loans.TotalAmountDue"] = DisclosureRules.Money(b.Plans.Sum(p => p.Row.TotalDue)),
            ["TILA.Loans.PaymentDueDate"] = DisclosureRules.Date(b.Plans.Min(p => p.Row.PaymentDueDate)),
        };
        for (var i = 0; i < schedule.Count; i++)
        {
            var prefix = $"TILA.Repayment.Row{i + 1}.";
            values[prefix + "NumberOfPayments"] = schedule[i].Count.ToString();
            values[prefix + "AmountOfPayment"] = schedule[i].Amount;
            values[prefix + "BeginningOn"] = DisclosureRules.Date(schedule[i].BeginningOn);
        }
        return values;
    }

    private static void Rows(Dictionary<string, string?> values, Built b, IEnumerable<LoanPlan> plans)
    {
        var i = 0;
        foreach (var p in plans)
        {
            var prefix = $"TILA.Loans.Loan{++i}.";
            values[prefix + "LoanNumber"] = p.Loan.LoanNumber;
            values[prefix + "LoanType"] = p.Loan.Program.LoanProgramName;
            values[prefix + "InterestRate"] = DisclosureRules.Rate(p.Row.InterestRate);
            values[prefix + "Balance"] = DisclosureRules.Money(p.Row.PrincipalBalance);
            values[prefix + "PastDue"] = DisclosureRules.Money(p.Row.AmountPastDue);
            values[prefix + "TotalDue"] = DisclosureRules.Money(p.Row.TotalDue);
        }
    }

    /// <summary>What kind of rate it is, in a sentence or two (fixed, variable and its schedule, the ACH discount).</summary>
    private static string RateDescription(List<Loan> loans, List<decimal> rates)
    {
        var parts = new List<string>();
        var variable = loans.Where(l => l.RateType == RateTypes.Variable).ToList();
        if (variable.Count == 0)
            parts.Add(rates.Count == 1 ? "Your interest rate is fixed for the life of the loan." : "Each loan's rate is fixed for the life of the loan (rates on page 2).");
        else
        {
            var labels = variable.Select(l => l.VariableRateSchedule?.Label).Where(x => x is not null).Distinct().ToList();
            parts.Add((variable.Count < loans.Count ? "Variable-rate loans" : "Your rate") + " can change"
                + (labels.Count > 0 ? $", following the {string.Join(" and ", labels)} rate schedule" : "")
                + ". The APR, finance charge and payments assume today's rate stays the same.");
        }
        if (loans.Where(l => l.AchRateDiscountApplied > 0).Select(l => l.AchRateDiscountApplied).Distinct().ToList() is { Count: > 0 } discounts)
            parts.Add($"Includes a {string.Join(" / ", discounts.Select(DisclosureRules.Rate))} discount for automatic debit (ACH), removed if ACH stops.");
        return string.Join(" ", parts);
    }

    private static string? Join(IEnumerable<string?> texts) =>
        texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()).Distinct().ToList() is { Count: > 0 } list ? string.Join("\n\n", list) : null;

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
