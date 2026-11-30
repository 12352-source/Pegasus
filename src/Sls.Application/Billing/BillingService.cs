using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Billing;

/// <param name="Made">Bills saved (or, on a dry run, that would be).</param>
/// <param name="Problems">Bills that couldn't be made, and why. The next run tries them again.</param>
public sealed record BillingRunSummary(DateOnly BilledDate, bool DryRun, IReadOnlyList<BillMade> Made, IReadOnlyList<string> Problems, string? PrintFolder);

public sealed record BillMade(int? BillingStatementId, string AccountNumber, int? BillingGroupId, byte? GroupNumber, IReadOnlyList<string> LoanNumbers,
    DateOnly DueDate, decimal TotalDue, string PrintStatus, string? HeldReason);

public sealed record BillSearch(string? AccountNumber, string? LoanNumber, int? LenderId, DateOnly? BilledFrom, DateOnly? BilledTo, string? PrintStatus);

public sealed record BillSummary(int BillingStatementId, string AccountNumber, string BorrowerName, string LenderName, int? BillingGroupId, byte? GroupNumber,
    DateOnly BilledDate, DateOnly DueDate, string BillType, decimal TotalDue, string PrintStatus, string? HeldReason, string LoanNumbers);

/// <summary>
/// Monthly bills (Q-97, Q-98; docs/02-data-model.md "BillingStatement"): the nightly billing run, the Billing Statements
/// page, and re-making a bill. Each bill is worked out from the loans' balances and schedules on the billed date, filled
/// from the lender's bill template, saved with its PDF, and written to the print folder unless it's held.
/// </summary>
public class BillingService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector,
    SaveAllowances allowances, BusinessClock business, IConfiguration configuration, IPrintFileStore printFiles)
{
    /// <summary>Where READY bills are written for staff to print (Q-48). Not set: bills are kept in the database only.</summary>
    public const string PrintFolderSetting = "Billing:PrintFolder";
    public const int MaxResults = 500;

    public string? PrintFolder => configuration[PrintFolderSetting] is { Length: > 0 } folder ? folder : null;

    // ---- The nightly run -------------------------------------------------------------------------------------

    /// <summary>
    /// Makes every bill due on <paramref name="billedDate"/>: each active loan's next due date after it, once its program's
    /// bill day has come, unless that loan already has a bill for that due date. A group's loans share a bill. Safe to rerun
    /// and catches up after a missed night. Each bill is saved on its own, so one failure doesn't stop the rest.
    /// </summary>
    public async Task<BillingRunSummary> RunAsync(DateOnly billedDate, bool dryRun, CancellationToken ct = default)
    {
        List<BillCandidate> due;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            due = await FindDueAsync(db, billedDate, ct);

        var made = new List<BillMade>();
        var problems = new List<string>();
        foreach (var bill in due.GroupBy(c => (c.BillingGroupId ?? -c.LoanId, c.DueDate)))
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            try
            {
                var statement = await BuildAsync(db, bill.Select(c => c.LoanId).ToList(), bill.Key.DueDate, billedDate, bill.First().BillingGroupId, ct);
                if (!dryRun)
                {
                    db.BillingStatements.Add(statement);
                    await db.SaveChangesAsync(ct);
                    await WriteToFolderAsync(db, statement, ct);
                }
                var account = await db.People.Where(p => p.PersonId == statement.PersonId).Select(p => p.AccountNumber).SingleAsync(ct);
                made.Add(new BillMade(dryRun ? null : statement.BillingStatementId, account, statement.BillingGroupId,
                    await db.BillingGroups.Where(g => g.BillingGroupId == statement.BillingGroupId).Select(g => (byte?)g.GroupNumber).SingleOrDefaultAsync(ct),
                    bill.Select(c => c.LoanNumber).ToList(), statement.DueDate, statement.TotalDue, statement.PrintStatus, statement.HeldReason));
            }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException or ArgumentException or IOException)
            {
                var loans = string.Join(", ", bill.Select(c => c.LoanNumber));
                problems.Add($"Loan(s) {loans} due {bill.Key.DueDate:yyyy-MM-dd}: {(ex is DbUpdateException ? "changed by someone else during the run, or already billed" : ex.Message)}");
            }
        }
        return new BillingRunSummary(billedDate, dryRun, made, problems, PrintFolder);
    }

    private sealed record BillCandidate(int LoanId, string LoanNumber, int? BillingGroupId, DateOnly DueDate);

    private static async Task<List<BillCandidate>> FindDueAsync(SlsDbContext db, DateOnly billedDate, CancellationToken ct)
    {
        var loans = await db.Loans.AsNoTracking().Where(l => l.LoanStatus == LoanStatuses.Active)
            .Select(l => new { l.LoanId, l.LoanNumber, l.BillingGroupId, l.NextPaymentDueDate, l.Program.BillDaysBeforeDue }).ToListAsync(ct);
        var schedules = await SchedulesAsync(db, loans.Select(l => l.LoanId).ToList(), ct);
        var candidates = new List<BillCandidate>();
        foreach (var l in loans)
        {
            var schedule = schedules[l.LoanId];
            var dueDate = BillRules.DueDateToBill(schedule, schedule.Payments.Select(p => p.DueDate), l.NextPaymentDueDate.Value, billedDate);
            if (billedDate >= dueDate.AddDays(-l.BillDaysBeforeDue)) candidates.Add(new(l.LoanId, l.LoanNumber, l.BillingGroupId, dueDate));
        }
        var ids = candidates.Select(c => c.LoanId).ToList();
        var billed = (await db.BillingStatementLoans.AsNoTracking().Where(b => ids.Contains(b.LoanId) && b.DueDate != null)
            .Select(b => new { b.LoanId, b.DueDate }).ToListAsync(ct)).Select(b => (b.LoanId, b.DueDate!.Value)).ToHashSet();
        return candidates.Where(c => !billed.Contains((c.LoanId, c.DueDate))).ToList();
    }

    // ---- The Billing Statements page --------------------------------------------------------------------------

    public async Task<List<BillSummary>> SearchAsync(BillSearch s, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.BillingStatements.AsNoTracking();
        if (Trim(s.AccountNumber) is { } account) query = query.Where(b => b.Person.AccountNumber == account);
        if (Trim(s.LoanNumber) is { } loan) query = query.Where(b => b.Loans.Any(l => l.Loan.LoanNumber == loan));
        if (s.LenderId is { } lender) query = query.Where(b => b.LenderId == lender);
        if (s.BilledFrom is { } from) query = query.Where(b => b.BilledDate >= from);
        if (s.BilledTo is { } to) query = query.Where(b => b.BilledDate <= to);
        if (Trim(s.PrintStatus) is { } status) query = query.Where(b => b.PrintStatus == status);
        var rows = await query.OrderByDescending(b => b.BilledDate).ThenByDescending(b => b.BillingStatementId).Take(MaxResults)
            .Select(b => new
            {
                b.BillingStatementId, b.Person.AccountNumber, Name = b.Person.FirstName + " " + b.Person.LastName, b.Lender.LenderName, b.BillingGroupId,
                GroupNumber = b.BillingGroup == null ? (byte?)null : b.BillingGroup.GroupNumber, b.BilledDate, b.DueDate, b.BillType, b.TotalDue, b.PrintStatus, b.HeldReason,
                Loans = b.Loans.OrderBy(l => l.Sequence).Select(l => l.Loan.LoanNumber).ToList(),
            }).ToListAsync(ct);
        return rows.Select(r => new BillSummary(r.BillingStatementId, r.AccountNumber, r.Name, r.LenderName, r.BillingGroupId, r.GroupNumber, r.BilledDate, r.DueDate,
            r.BillType, r.TotalDue, r.PrintStatus, r.HeldReason, string.Join(", ", r.Loans))).ToList();
    }

    public async Task<BillingStatement?> GetAsync(int statementId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.BillingStatements.AsNoTracking().Include(b => b.Loans.OrderBy(l => l.Sequence)).ThenInclude(l => l.Loan)
            .SingleOrDefaultAsync(b => b.BillingStatementId == statementId, ct);
    }

    /// <summary>The bill's PDF, exactly as it was made. Needs view access to it.</summary>
    public async Task<byte[]> PdfAsync(int statementId, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanView(nameof(BillingStatement), nameof(BillingStatement.PdfContent)))
            throw new FieldPermissionException(["view Billing Statement › Pdf Content"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.BillingStatements.Where(b => b.BillingStatementId == statementId).Select(b => b.PdfContent).SingleOrDefaultAsync(ct)
            ?? throw new ValidationException("This bill isn't on file.");
    }

    /// <summary>Marks a bill printed or mailed (or back to ready). A held or replaced bill can't be marked.</summary>
    public async Task SetPrintStatusAsync(int statementId, byte[] rowVersion, string status, CancellationToken ct = default)
    {
        if (status is not (BillPrintStatuses.Ready or BillPrintStatuses.Printed or BillPrintStatuses.Mailed))
            throw new ValidationException("Choose ready, printed or mailed.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var bill = await db.BillingStatements.SingleOrDefaultAsync(b => b.BillingStatementId == statementId, ct) ?? throw new ValidationException("This bill isn't on file.");
        if (bill.PrintStatus is BillPrintStatuses.Held or BillPrintStatuses.Replaced or BillPrintStatuses.Cancelled)
            throw new ValidationException($"This bill is {bill.PrintStatus.ToLowerInvariant()}. {(bill.PrintStatus == BillPrintStatuses.Held ? "Fix the borrower's address, then re-make it." : bill.PrintStatus == BillPrintStatuses.Cancelled ? "The loan was deferred for this due date." : "Use the bill that replaced it.")}");
        db.Entry(bill).Property(b => b.RowVersion).OriginalValue = rowVersion;
        bill.PrintStatus = status;
        await EntityEditing.SaveAsync(db, ct); // the guard checks Update on the print status
    }

    /// <summary>
    /// Re-makes a bill as of today, for the same loans and due date (e.g. after a returned address is fixed). The old bill is
    /// kept, marked replaced. Needs Add on Billing Statement.
    /// </summary>
    public async Task<int> RemakeAsync(int statementId, byte[] rowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(BillingStatement))) throw new FieldPermissionException(["add Billing Statement records"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var old = await db.BillingStatements.Include(b => b.Loans).SingleOrDefaultAsync(b => b.BillingStatementId == statementId, ct)
            ?? throw new ValidationException("This bill isn't on file.");
        if (old.PrintStatus == BillPrintStatuses.Replaced) throw new ValidationException("This bill has already been replaced. Re-make the newer one.");
        if (old.PrintStatus == BillPrintStatuses.Cancelled) throw new ValidationException("This bill was cancelled because the loan was deferred for this due date.");
        db.Entry(old).Property(b => b.RowVersion).OriginalValue = rowVersion;

        // Loans paid off since are still billed again here: the new bill shows them with nothing due.
        var loanIds = old.Loans.OrderBy(l => l.Sequence).Select(l => l.LoanId).ToList();
        var bill = await BuildAsync(db, loanIds, old.DueDate, business.Today, old.BillingGroupId, ct, includeInactive: true);
        bill.ReplacesBillingStatementId = old.BillingStatementId;
        old.PrintStatus = BillPrintStatuses.Replaced;
        foreach (var row in old.Loans) row.DueDate = null; // the new bill's rows take their place
        db.BillingStatements.Add(bill);

        using (allowances.Allow(
                   new FieldKey(nameof(BillingStatementLoan), FieldCatalog.CreateField), new FieldKey(nameof(BillingStatementLoan), nameof(BillingStatementLoan.DueDate)),
                   new FieldKey(nameof(BillingStatement), nameof(BillingStatement.PrintStatus))))
            await EntityEditing.SaveAsync(db, ct);
        using (allowances.Allow(new FieldKey(nameof(BillingStatement), nameof(BillingStatement.PrintStatus)), new FieldKey(nameof(BillingStatement), nameof(BillingStatement.HeldReason))))
            await WriteToFolderAsync(db, bill, ct);
        return bill.BillingStatementId;
    }

    // ---- Working out one bill --------------------------------------------------------------------------------

    private async Task<BillingStatement> BuildAsync(SlsDbContext db, List<int> loanIds, DateOnly dueDate, DateOnly billedDate, int? groupId,
        CancellationToken ct, bool includeInactive = false)
    {
        var loans = await db.Loans.AsNoTracking().Include(l => l.Program).Where(l => loanIds.Contains(l.LoanId)).ToListAsync(ct);
        if (!includeInactive) loans = loans.Where(l => l.LoanStatus == LoanStatuses.Active).ToList();
        loans = loans.OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).ToList();
        if (loans.Count == 0) throw new ValidationException("None of the bill's loans are active.");
        if (loans.Count > BillRules.MaxLoans) throw new ValidationException($"A bill holds at most {BillRules.MaxLoans} loans.");

        var lender = await db.Lenders.AsNoTracking().SingleAsync(l => l.LenderId == loans[0].LenderId, ct);
        if (lender.BillTemplateCode is null || lender.PaymentAddressLine1 is null)
            throw new ValidationException($"Lender {lender.LenderCode} needs a bill template and a payment mailing address (Lenders page, Billing tab) before its first bill.");
        var template = await db.CorrespondenceTemplates.AsNoTracking()
            .SingleOrDefaultAsync(t => t.TemplateCode == lender.BillTemplateCode && t.Channel == CorrespondenceChannels.Bill && t.IsActive, ct);
        if (template?.PdfTemplate is not { Length: > 0 } pdf)
            throw new ValidationException($"Lender {lender.LenderCode}'s bill template {lender.BillTemplateCode} is missing, inactive, or has no PDF.");

        var borrowerIds = await db.LoanParties.AsNoTracking().Where(p => loanIds.Contains(p.LoanId) && p.Role == PartyRoles.Borrower)
            .Select(p => p.PersonId).Distinct().ToListAsync(ct);
        if (borrowerIds.Count != 1) throw new ValidationException("A bill's loans must all have the same borrower.");
        var person = await db.People.AsNoTracking().Include(p => p.Addresses).SingleAsync(p => p.PersonId == borrowerIds[0], ct);
        var group = groupId is { } g ? await db.BillingGroups.AsNoTracking().SingleOrDefaultAsync(x => x.BillingGroupId == g, ct) : null;

        var schedules = await SchedulesAsync(db, loans.Select(l => l.LoanId).ToList(), ct);
        var bill = new BillingStatement
        {
            PersonId = person.PersonId, LenderId = lender.LenderId, BillingGroupId = group?.BillingGroupId, DueDate = dueDate, BilledDate = billedDate,
            TemplateCode = template.TemplateCode, TemplateVersion = template.Version,
            BillType = (group?.PaymentMethod ?? loans[0].PaymentMethod) == PaymentMethods.Ach ? BillTypes.Ach : BillTypes.Paper,
        };

        // The period: the day after this borrower's previous bill for these loans, else the first loan's open date.
        var previous = await db.BillingStatementLoans.AsNoTracking()
            .Where(r => loanIds.Contains(r.LoanId) && r.BillingStatement.PrintStatus != BillPrintStatuses.Replaced && r.BillingStatement.PrintStatus != BillPrintStatuses.Cancelled && r.BillingStatement.BilledDate < billedDate)
            .MaxAsync(r => (DateOnly?)r.BillingStatement.BilledDate, ct);
        bill.PeriodStartDate = previous?.AddDays(1) ?? loans.Min(l => l.LoanOpenDate);
        var payments = await db.Payments.AsNoTracking()
            .Where(p => loanIds.Contains(p.LoanId) && !p.IsReversed && !p.IsForgiveness && p.ProcessedDate >= bill.PeriodStartDate && p.ProcessedDate <= billedDate)
            .ToListAsync(ct);

        byte sequence = 0;
        foreach (var loan in loans)
        {
            var schedule = schedules[loan.LoanId];
            var active = loan.LoanStatus == LoanStatuses.Active;
            var figures = active
                ? BillRules.FiguresFor(schedule, dueDate, loan.NextPaymentDueDate.Value, loan.PartialPaymentAmount, loan.AllFeesOwed)
                : new BillRules.LoanFigures(0m, 0m, 0m, 0m);
            var paid = payments.Where(p => p.LoanId == loan.LoanId).ToList();
            bill.Loans.Add(new BillingStatementLoan
            {
                LoanId = loan.LoanId, DueDate = dueDate, Sequence = ++sequence, Installment = figures.Installment,
                AmountPastDue = figures.PastDue, CurrentDue = figures.Current, LateFeesDue = figures.LateFees, TotalDue = figures.Total,
                InterestRate = loan.CurrentInterestRate, PrincipalBalance = loan.PrincipalBalance,
                InterestAccrued = Math.Max(0m, InterestMath.ToCents(loan.InterestAccrued)), NextPaymentDueDate = loan.NextPaymentDueDate!.Value,
                PaymentsReceived = paid.Sum(p => p.InterestAmount + p.LateFeeAmount + p.ReturnedFeeAmount + p.SkipTraceFeeAmount + p.PrincipalAmount),
                PrincipalPaid = paid.Sum(p => p.PrincipalAmount), InterestPaid = paid.Sum(p => p.InterestAmount), FeesPaid = paid.Sum(p => p.LateFeeAmount + p.ReturnedFeeAmount + p.SkipTraceFeeAmount),
            });
        }
        bill.AmountPastDue = bill.Loans.Sum(l => l.AmountPastDue);
        bill.CurrentDue = bill.Loans.Sum(l => l.CurrentDue);
        bill.LateFeesDue = bill.Loans.Sum(l => l.LateFeesDue);
        bill.TotalDue = bill.AmountPastDue + bill.CurrentDue + bill.LateFeesDue;
        bill.PaymentsReceived = bill.Loans.Sum(l => l.PaymentsReceived);
        bill.PrincipalPaid = bill.Loans.Sum(l => l.PrincipalPaid);
        bill.InterestPaid = bill.Loans.Sum(l => l.InterestPaid);
        bill.FeesPaid = bill.Loans.Sum(l => l.FeesPaid);
        bill.LastPaymentDate = payments.Count > 0 ? payments.Max(p => p.EffectiveDate) : null;

        string? achLast4 = null;
        if (bill.BillType == BillTypes.Ach)
        {
            bill.AchDebitDate = BankingDays.OnOrBefore(dueDate.AddDays(-loans[0].Program.AchDebitDaysBeforeDue)); // a weekend or bank holiday: the banking day before (Q-74, proposed)
            var account = group?.AchAccountNumber ?? loans[0].AchAccountNumber;
            var number = account is { Length: > 0 } a ? protector.Unprotect(a) : null;
            achLast4 = number is { Length: >= 4 } ? number[^4..] : null; // only the last 4 digits are ever printed
        }

        // The borrower's primary address, unless it's returned mail: then the bill is kept but held (Q-98).
        var address = person.Addresses.FirstOrDefault(x => x.IsPrimary) ?? person.Addresses.FirstOrDefault();
        if (address is null) (bill.PrintStatus, bill.HeldReason) = (BillPrintStatuses.Held, "The borrower has no address.");
        else
        {
            bill.PersonAddressId = address.PersonAddressId;
            if (address.ReturnedMailCode != ReturnedMailCodes.None)
                (bill.PrintStatus, bill.HeldReason) = (BillPrintStatuses.Held, $"The borrower's address is marked {address.ReturnedMailCode.ToLowerInvariant()} mail.");
        }

        var message = await MessageForAsync(db, lender.LenderId, loans.Select(l => l.LoanTypeCode).Distinct().ToList(), billedDate, ct);
        bill.BillMessageId = message?.BillMessageId;

        var fields = BillPdf.FieldNames(pdf).ToHashSet(StringComparer.Ordinal);
        if (loans.Count > BillRules.LoansPerPage && !(fields.Contains("Bill.Statement.PageNumber") && fields.Contains("Bill.Statement.PageNumber.Page2")))
            throw new ValidationException($"This bill has {loans.Count} loans, so it needs a second bill page, but template {template.TemplateCode} has no page-number fields "
                + "(Bill.Statement.PageNumber and Bill.Statement.PageNumber.Page2). Add them to the template, then the next run makes it.");

        bill.PdfContent = BillPdf.Fill(pdf, Copies(new BillContent(bill, loans, schedules, person, address, lender, message, achLast4, group?.GroupNumber), BillPdf.PageCount(pdf)));
        return bill;
    }

    private static async Task<BillMessage?> MessageForAsync(SlsDbContext db, int lenderId, List<string> programs, DateOnly day, CancellationToken ct)
    {
        var messages = await db.BillMessages.AsNoTracking()
            .Where(m => m.LenderId == lenderId && m.StartDate <= day && (m.EndDate == null || m.EndDate >= day)).ToListAsync(ct);
        // A program's own message wins over a lender-wide one, but only if it covers every loan on the bill; then the newest.
        return messages.Where(m => m.LoanTypeCode is null || (programs.Count == 1 && programs[0] == m.LoanTypeCode))
            .OrderBy(m => m.LoanTypeCode is null ? 1 : 0).ThenByDescending(m => m.StartDate).ThenByDescending(m => m.BillMessageId).FirstOrDefault();
    }

    private sealed record BillContent(BillingStatement Bill, List<Loan> Loans, Dictionary<int, RepaymentSchedule> Schedules, Person Person,
        PersonAddress? Address, Lender Lender, BillMessage? Message, string? AchLast4, byte? GroupNumber);

    /// <summary>
    /// The field values for each filled copy of the template, and which of its pages to keep (Q-98): up to 8 loans, the bill
    /// page and the information page; 9–16, the bill page twice (loans 1–8, then 9–16) and then the information page.
    /// </summary>
    private static List<(IReadOnlyDictionary<string, string?>, IReadOnlyList<int>)> Copies(BillContent c, int templatePages)
    {
        var bill = c.Bill;
        var two = bill.Loans.Count > BillRules.LoansPerPage;
        var pages = BillRules.PageCount(bill.Loans.Count);
        var infoPages = Enumerable.Range(1, Math.Max(0, templatePages - 1)).ToList();

        var first = Header(c);
        first["Bill.Statement.PageNumber"] = BillRules.PageLabel(1, pages);
        first["Bill.Statement.PageNumber.Page2"] = BillRules.PageLabel(pages, pages);
        Coupon(first, c);
        Rows(first, c, bill.Loans.Take(BillRules.LoansPerPage));
        Information(first, c);
        if (!two) return [(first, [0, .. infoPages])];

        var second = Header(c);
        second["Bill.Statement.PageNumber"] = BillRules.PageLabel(2, pages);
        second["Bill.Payment.PaymentAmount"] = "SEE PAGE 1"; // one coupon per payment: the rest of this page's coupon stays blank
        foreach (var couponField in new[] { "Bill.Summary.TotalAmountDue", "Bill.Customer.MailingAddress", "Bill.Payment.MailingAddress" }) second.Remove(couponField);
        Rows(second, c, bill.Loans.Skip(BillRules.LoansPerPage));
        return [(first, [0]), (second, [0]), (first, infoPages)];
    }

    private static Dictionary<string, string?> Header(BillContent c)
    {
        var b = c.Bill;
        var name = BorrowerName(c.Person);
        var account = $"{c.Person.AccountNumber}-{PartyRoles.Borrower}";
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Bill.Customer.Name"] = name, ["Bill.Customer.Name.Page2"] = name,
            ["Bill.Account.Number"] = account, ["Bill.Account.Number.Page2"] = account,
            ["Bill.Statement.DateBilled"] = BillRules.Date(b.BilledDate), ["Bill.Statement.DateBilled.Page2"] = BillRules.Date(b.BilledDate),
            ["Bill.Statement.DateDue"] = BillRules.Date(b.DueDate), ["Bill.Statement.DateDue.Page2"] = BillRules.Date(b.DueDate),
            ["Bill.Summary.LastPaymentDate"] = b.LastPaymentDate is { } last ? BillRules.Date(last) : null,
            ["Bill.Summary.PrincipalPaid"] = BillRules.Money(b.PrincipalPaid),
            ["Bill.Summary.InterestPaid"] = BillRules.Money(b.InterestPaid),
            ["Bill.Summary.FeesPaid"] = BillRules.Money(b.FeesPaid),
            ["Bill.Summary.PaymentsReceived"] = BillRules.Money(b.PaymentsReceived),
            ["Bill.Summary.BillType"] = b.BillType == BillTypes.Ach ? "AUTOMATIC DEBIT" : "PAPER BILL",
            ["Bill.Summary.AmountPastDue"] = BillRules.Money(b.AmountPastDue),
            ["Bill.Summary.CurrentDue"] = BillRules.Money(b.CurrentDue),
            ["Bill.Summary.PrincipalInterestDue"] = BillRules.Money(b.AmountPastDue + b.CurrentDue),
            ["Bill.Summary.LateFees"] = BillRules.Money(b.LateFeesDue),
            ["Bill.Summary.TotalAmountDue"] = BillRules.Money(b.TotalDue),
            ["Bill.Customer.MailingAddress"] = c.Address is { } a ? AddressText(a.AddressLine1, a.AddressLine2, a.AddressLine3, a.City, a.StateProvince, a.PostalCode, a.CountryCode, name) : null,
            ["Bill.Payment.MailingAddress"] = AddressText(c.Lender.PaymentAddressLine1, c.Lender.PaymentAddressLine2, c.Lender.PaymentAddressLine3,
                c.Lender.PaymentCity, c.Lender.PaymentStateProvince, c.Lender.PaymentPostalCode, c.Lender.PaymentCountryCode, c.Lender.LenderName),
        };
        return values;
    }

    private static void Coupon(Dictionary<string, string?> values, BillContent c)
    {
        // Q-106: the group number goes after the account and role on the part sent back, so the payment is matched to its group.
        values["Bill.Account.Number.Coupon"] = c.GroupNumber is { } group ? $"{values["Bill.Account.Number"]}-{group}" : values["Bill.Account.Number"];
        values["Bill.Statement.DateDue.Coupon"] = values["Bill.Statement.DateDue"];
        values["Bill.Payment.PaymentAmount"] = c.Bill.BillType == BillTypes.Ach ? "AUTOMATIC DEBIT" : null; // the borrower writes it in
    }

    private static void Rows(Dictionary<string, string?> values, BillContent c, IEnumerable<BillingStatementLoan> rows)
    {
        var i = 0;
        foreach (var row in rows)
        {
            var loan = c.Loans.Single(l => l.LoanId == row.LoanId);
            var prefix = $"Bill.Loans.Loan{++i}.";
            values[prefix + "LoanNumber"] = loan.LoanNumber;
            values[prefix + "Program"] = loan.Program.LoanProgramName;
            values[prefix + "Status"] = loan.LoanStatus;
            values[prefix + "Owner"] = c.Lender.LenderName;
            values[prefix + "MonthlyInstallment"] = BillRules.Money(row.Installment);
            values[prefix + "InterestRate"] = BillRules.Rate(row.InterestRate);
            values[prefix + "Balance"] = BillRules.Money(row.PrincipalBalance);
            values[prefix + "AmountPastDue"] = BillRules.Money(row.AmountPastDue);
            values[prefix + "TotalAmountDue"] = BillRules.Money(row.TotalDue);
        }
    }

    private static void Information(Dictionary<string, string?> values, BillContent c)
    {
        var b = c.Bill;
        values["Bill.Messages.Title"] = c.Message?.Title;
        values["Bill.Messages.Body"] = c.Message?.Body;
        values["Bill.Servicer.Phone"] = Phone(c.Lender.BorrowerCallCenterPhone);
        values["Bill.Servicer.Website"] = c.Lender.Website;
        values["Bill.Payment.RoutingCode"] = c.Lender.BillReferenceCode;

        string? instructions = null;
        if (b.TotalDue == 0)
        {
            // Paid ahead: when the next payment is due, and how much.
            var next = b.Loans.Min(l => l.NextPaymentDueDate);
            var amount = c.Loans.Where(l => l.NextPaymentDueDate == next && l.LoanStatus == LoanStatuses.Active).Sum(l => c.Schedules[l.LoanId].AmountDue(next));
            instructions = $"No payment is due this month. Your next payment of {BillRules.Money(amount)} is due {BillRules.Date(next)}.";
        }
        else if (b.BillType == BillTypes.Ach && b.AchDebitDate is { } debit)
            instructions = $"Your payment of {BillRules.Money(b.TotalDue)} will be debited from your bank account"
                + (c.AchLast4 is { } last4 ? $" ending {last4}" : "") + $" on {BillRules.Date(debit)}. Please do not send a payment.";
        values["Bill.Messages.AdditionalInstructions"] = instructions;
    }

    /// <summary>A US number (+1 and 10 digits) as (512) 555-0100; anything else as stored.</summary>
    internal static string? Phone(string? number) =>
        number is { Length: 12 } n && n.StartsWith("+1") && n[2..].All(char.IsAsciiDigit) ? $"({n[2..5]}) {n[5..8]}-{n[8..]}" : number;

    internal static string BorrowerName(Person p)
    {
        var generation = p.GenerationCode switch
        {
            "J" => "Jr", "S" => "Sr", "2" => "II", "3" => "III", "4" => "IV", "5" => "V", "6" => "VI", "7" => "VII", "8" => "VIII", "9" => "IX", _ => null,
        };
        return string.Join(' ', new[] { p.FirstName, p.MiddleInitial, p.LastName, generation }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    internal static string AddressText(string? line1, string? line2, string? line3, string? city, string? state, string? postal, string country, string? name)
    {
        var cityLine = string.Join(' ', new[] { city is null ? null : city + (state is null ? "" : ","), state, postal }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return string.Join('\n', new[] { name, line1, line2, line3, cityLine, country == "US" ? null : country }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    /// <summary>Writes a READY bill to the print folder (Q-48). If the folder can't be written, the bill is held with the reason.</summary>
    private async Task WriteToFolderAsync(SlsDbContext db, BillingStatement bill, CancellationToken ct)
    {
        if (bill.PrintStatus != BillPrintStatuses.Ready || PrintFolder is not { } folder) return;
        var lenderCode = await db.Lenders.Where(l => l.LenderId == bill.LenderId).Select(l => l.LenderCode).SingleAsync(ct);
        var account = await db.People.Where(p => p.PersonId == bill.PersonId).Select(p => p.AccountNumber).SingleAsync(ct);
        try
        {
            await printFiles.WriteAsync(folder, $"{bill.BilledDate:yyyy-MM-dd}_{lenderCode}_{account}_{bill.BillingStatementId}.pdf", bill.PdfContent, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            bill.PrintStatus = BillPrintStatuses.Held;
            bill.HeldReason = "It couldn't be written to the print folder: " + ex.Message;
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task<Dictionary<int, RepaymentSchedule>> SchedulesAsync(SlsDbContext db, List<int> loanIds, CancellationToken ct)
    {
        var terms = await db.PaymentTerms.AsNoTracking().Where(t => loanIds.Contains(t.LoanId)).ToListAsync(ct);
        var byLoan = terms.ToLookup(t => t.LoanId);
        return loanIds.ToDictionary(id => id, id => RepaymentSchedule.Build(byLoan[id].Select(TermPlan.Step)));
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
