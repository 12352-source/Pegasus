using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.LoanLoad;

/// <summary>
/// Loads a batch of new loans from the originating system (docs/04-loan-load-api.md). Each loan is
/// checked and saved on its own, so one bad loan doesn't stop the rest. Everything is saved as SYSTEM;
/// the batch log records which API client sent it. Never logs SSN, license or bank values.
/// </summary>
public class LoanLoadService(
    IDbContextFactory<SlsDbContext> dbFactory, ISensitiveDataProtector protector, ISsnHasher ssnHasher,
    TimeProvider clock, ILogger<LoanLoadService> logger, BillingGroupAssigner groupAssigner)
{
    public const int MaxLoans = 500;

    /// <summary>Problems that make the whole batch unreadable (the API answers 400).</summary>
    public static List<LoadError> CheckBatch(LoanLoadRequest? request)
    {
        var errors = new List<LoadError>();
        if (request is null) return [new("", "the request body is empty")];
        if (string.IsNullOrWhiteSpace(request.BatchId)) errors.Add(new("batchId", "is required"));
        else if (request.BatchId.Trim().Length > 50) errors.Add(new("batchId", "can be at most 50 characters"));
        if (request.Loans is not { Count: >= 1 and <= MaxLoans }) errors.Add(new("loans", $"must hold 1 to {MaxLoans} loans"));
        else if (request.Loans.Any(l => l is null)) errors.Add(new("loans", "can't contain empty entries"));
        return errors;
    }

    public async Task<LoanLoadResponse> LoadAsync(LoanLoadRequest request, int apiClientId, CancellationToken ct = default)
    {
        var batchProblems = CheckBatch(request);
        if (batchProblems.Count > 0) throw new ArgumentException(string.Join("; ", batchProblems.Select(e => $"{e.Field} {e.Message}")));
        var loans = request.Loans!;

        await using var logDb = await dbFactory.CreateDbContextAsync(ct);
        var batch = new LoanLoadBatch
        {
            BatchId = request.BatchId!.Trim(), ApiClientId = apiClientId,
            ReceivedAtUtc = clock.GetUtcNow().UtcDateTime, ReceivedCount = loans.Count,
        };
        logDb.LoanLoadBatches.Add(batch);
        await logDb.SaveChangesAsync(ct);

        // R-29: every loan in the batch comes from the key's agency.
        var agency = await logDb.ApiClients.Where(c => c.ApiClientId == apiClientId).Select(c => c.AgencyCode).SingleAsync(ct);
        var reference = await LoadReferenceDataAsync(ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var results = new List<LoanLoadItemResult>();

        for (var i = 0; i < loans.Count; i++)
        {
            var (result, loanId) = await LoadOneAsync(loans[i], $"loans[{i}]", agency, reference, today, ct);
            results.Add(result);

            logDb.LoanLoadResults.Add(new LoanLoadResult
            {
                Batch = batch, Position = i, Status = result.Status, LoanId = loanId,
                SourceLoanId = Truncate(loans[i].SourceLoanId?.Trim() ?? "", 50),
                Errors = result.Errors.Count == 0 ? null : string.Join("\n", result.Errors.Select(e => $"{e.Field}: {e.Message}")),
            });
            switch (result.Status)
            {
                case LoanLoadStatuses.Loaded: batch.LoadedCount++; break;
                case LoanLoadStatuses.Duplicate: batch.DuplicateCount++; break;
                default: batch.RejectedCount++; break;
            }
            await logDb.SaveChangesAsync(ct); // the log keeps up even if a later loan fails badly
        }

        batch.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        await logDb.SaveChangesAsync(ct);
        logger.LogInformation("Loan load batch {BatchId} (log {LogId}) from API client {ApiClientId}: {Loaded} loaded, {Duplicates} duplicates, {Rejected} rejected",
            batch.BatchId, batch.LoanLoadBatchId, apiClientId, batch.LoadedCount, batch.DuplicateCount, batch.RejectedCount);

        return new LoanLoadResponse(batch.BatchId, batch.ReceivedCount, batch.LoadedCount, batch.DuplicateCount, batch.RejectedCount, results);
    }

    private async Task<ReferenceData> LoadReferenceDataAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return new ReferenceData(
            await db.Lenders.AsNoTracking().ToDictionaryAsync(l => l.LenderCode, StringComparer.Ordinal, ct),
            await db.LoanPrograms.AsNoTracking().ToDictionaryAsync(p => p.LoanTypeCode, StringComparer.Ordinal, ct),
            (await db.VariableRateEntries.AsNoTracking().ToListAsync(ct))
                .GroupBy(e => e.VariableRateScheduleId).ToDictionary(g => g.Key, g => g.ToList()));
    }

    private async Task<(LoanLoadItemResult, int?)> LoadOneAsync(
        LoanLoadItem item, string path, string agency, ReferenceData reference, DateOnly today, CancellationToken ct)
    {
        var sourceLoanId = item.SourceLoanId?.Trim() ?? "";

        // A loan already loaded is a duplicate whatever else it holds: resending a batch must be safe.
        if (sourceLoanId is { Length: > 0 and <= 50 } && await FindExistingAsync(agency, sourceLoanId, ct) is { } existing)
            return existing;

        var errors = LoanLoadValidator.Check(item, path, reference, today);
        if (errors.Count > 0) return (Rejected(sourceLoanId, errors), null);
        var loadsDeferred = reference.ProgramsByCode[item.LoanTypeCode!.Trim()].LoadsIntoDefermentTypeCode is not null;
        var terms = loadsDeferred ? IgnoreTerms(item, path) : PlanTerms(item, path, reference, today);
        if (terms.Error is { } termError) return (Rejected(sourceLoanId, [termError]), null);

        var sourceAccountNumber = item.SourceAccountNumber?.Trim() is { Length: > 0 } number ? number : null;

        // A unique-index clash means another batch got there first: the same loan (a duplicate), a new
        // person with the same SSN, or another loan with the same account number (try once more, and
        // this time they'll be found).
        for (var attempt = 1; ; attempt++)
        {
            if (sourceAccountNumber is not null && await AccountNumberTakenAsync(agency, sourceAccountNumber, ct))
                return (Rejected(sourceLoanId, [new($"{path}.sourceAccountNumber", "another loan from this agency already has this account number")]), null);
            try
            {
                return await SaveAsync(item, path, agency, sourceLoanId, sourceAccountNumber, reference, terms, ct);
            }
            catch (DbUpdateException ex)
            {
                if (await FindExistingAsync(agency, sourceLoanId, ct) is { } raced) return raced;
                if (attempt < 2) continue;
                // The database's message can quote the clashing value, so only the type is logged.
                logger.LogWarning("Loan at {Path} couldn't be saved after a retry ({Error})", path, ex.InnerException?.GetType().Name ?? ex.GetType().Name);
                return (Rejected(sourceLoanId, [new(path, "couldn't be saved because another load was changing the same records; send it again")]), null);
            }
        }
    }

    private async Task<(LoanLoadItemResult, int?)?> FindExistingAsync(string agency, string sourceLoanId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Where(l => l.SourceAgencyCode == agency && l.SourceLoanId == sourceLoanId)
            .Select(l => new
            {
                l.LoanId, l.LoanNumber,
                Borrower = l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => p.Person.AccountNumber).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(ct);
        return loan is null ? null
            : (new LoanLoadItemResult(sourceLoanId, LoanLoadStatuses.Duplicate, loan.LoanNumber, loan.Borrower, [], [], null), loan.LoanId);
    }

    private async Task<bool> AccountNumberTakenAsync(string agency, string sourceAccountNumber, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Loans.AnyAsync(l => l.SourceAgencyCode == agency && l.SourceAccountNumber == sourceAccountNumber, ct);
    }

    private static LoanLoadItemResult Rejected(string sourceLoanId, List<LoadError> errors) =>
        new(sourceLoanId, LoanLoadStatuses.Rejected, null, null, errors, [], null);

    private sealed record PlannedTerms(PaymentTerm? Term, List<LoadError> Warnings, LoadError? Error);

    /// <summary>A loan to a program that loads deferred has no payment term (R-76, R-78): any term sent is ignored with a warning.</summary>
    private static PlannedTerms IgnoreTerms(LoanLoadItem item, string path) => new(null,
        item.PaymentTerm is null ? [] : [new($"{path}.paymentTerm", "was ignored: this program loads loans deferred, and terms are made when repayment starts")], null);

    /// <summary>
    /// The loan's payment term (docs/04-loan-load-api.md, "Payment terms", Q-88): as sent if it pays the loan off;
    /// the payment raised if it doesn't; made up from the program if not sent. Checked from the principal on the
    /// interest start date, each payment made on its due date, at the program's rate.
    /// </summary>
    private static PlannedTerms PlanTerms(LoanLoadItem item, string path, ReferenceData reference, DateOnly today)
    {
        var program = reference.ProgramsByCode[item.LoanTypeCode!.Trim()];
        var interestStart = item.InterestStartDate!.Value;
        var rate = reference.RateFor(program, interestStart)!.Value;
        var firstDue = DueDates.FirstDueDate(interestStart, program.DaysToFirstPayment);
        var start = new PayoffCalculator.Start(interestStart, today, item.PrincipalBalance!.Value, 0m, 0m);
        var p = $"{path}.paymentTerm";
        var warnings = new List<LoadError>();

        var sentCount = item.PaymentTerm?.NumberOfPayments;
        var sentAmount = item.PaymentTerm?.ExpectedPaymentAmount;
        var term = new PaymentTerm
        {
            ExpectedPaymentAmount = sentAmount ?? 0m, NumberOfPayments = sentCount ?? program.MaximumRepaymentTermMonths,
            EffectiveDate = interestStart, FirstPaymentDueDate = firstDue,
        };
        TermPlan Play() => TermPlan.Build([term], firstDue, start, rate);
        if (sentCount is null)
            warnings.Add(new($"{p}.numberOfPayments", $"wasn't sent, so the program's maximum of {term.NumberOfPayments} was used"));

        var plan = Play();
        if (sentAmount is null || !plan.Outcome.PaysOff)
        {
            if (PayoffCalculator.PaymentNeeded(start, rate, plan.Remaining, termId: 0) is not { } needed)
                return new(term, warnings, new LoadError(p, "couldn't be worked out for this loan"));
            term.ExpectedPaymentAmount = Math.Max(needed, program.MinimumPaymentAmount);
            plan = Play();
            if (term.ExpectedPaymentAmount > needed) // the minimum pays off sooner: only as many payments as it takes
            {
                term.NumberOfPayments = plan.Outcome.Used;
                plan = Play();
            }
            warnings.Add(new($"{p}.expectedPaymentAmount", sentAmount is null
                ? $"wasn't sent, so it was set to {term.ExpectedPaymentAmount:0.00} for {term.NumberOfPayments} payments"
                : $"didn't pay off the loan in {term.NumberOfPayments} payments, so it was raised to {term.ExpectedPaymentAmount:0.00}"));
        }
        else if (plan.Outcome.PaysOffEarly)
            warnings.Add(new(p, $"pays off the loan in {plan.Outcome.Used} payments, before the last of the {term.NumberOfPayments} sent"));

        if (!plan.Outcome.PaysOff) return new(term, warnings, new LoadError(p, "couldn't be worked out for this loan"));
        plan.Stamp(term);
        return new(term, warnings, null);
    }

    /// <summary>Saves the loan, its people and its payment term in one transaction.</summary>
    private async Task<(LoanLoadItemResult, int?)> SaveAsync(LoanLoadItem item, string path, string agency, string sourceLoanId,
        string? sourceAccountNumber, ReferenceData reference, PlannedTerms terms, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var numbers = new NumberAssigner(db);
        var program = reference.ProgramsByCode[item.LoanTypeCode!.Trim()];

        // Each person: the one on file with this SSN (only if the name or date of birth agrees, Q-99) or a new one.
        // Nothing is saved before the last person is found, so a refusal leaves nothing behind.
        var people = new List<(PersonDetails Details, string Path)> { (item.Borrower!, $"{path}.borrower") };
        if (item.Cosigner is not null) people.Add((item.Cosigner, $"{path}.cosigner"));
        people.AddRange((item.References ?? []).Select((r, i) => (r, $"{path}.references[{i}]")));
        var found = new List<Person>();
        foreach (var (details, personPath) in people)
        {
            if (await FindOrAddPersonAsync(db, numbers, details, ct) is not { } person)
                return (Rejected(sourceLoanId, [new($"{personPath}.ssn", "doesn't match the person on file with this SSN: the name and date of birth are different. Check the SSN, or contact servicing")]), null);
            found.Add(person);
        }
        var borrower = found[0];
        // A fresh copy each attempt, so a failed attempt's context leaves nothing on it. A program that loads deferred has no term (R-76).
        PaymentTerm? term = null;
        if (terms.Term is { } p)
            term = new PaymentTerm
            {
                ExpectedPaymentAmount = p.ExpectedPaymentAmount, NumberOfPayments = p.NumberOfPayments, EffectiveDate = p.EffectiveDate,
                FirstPaymentDueDate = p.FirstPaymentDueDate, AnnualPercentageRate = p.AnnualPercentageRate, AmountFinanced = p.AmountFinanced,
                FinanceCharge = p.FinanceCharge, TotalOfPayments = p.TotalOfPayments, NumberOfPaymentsLeft = p.NumberOfPaymentsLeft,
                FinalPaymentAmount = p.FinalPaymentAmount, FinalPaymentDueDate = p.FinalPaymentDueDate, DisclosureStatus = p.DisclosureStatus,
            };
        var deferredType = program.LoadsIntoDefermentTypeCode;
        var trigger = deferredType is null ? (DateOnly?)null
            : DefermentRules.RepaymentTriggerDate(item.RepaymentTriggerDate, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), program.DefaultDefermentMonths);

        var loan = new Loan
        {
            LoanNumber = await numbers.NextLoanNumberAsync(ct),
            SourceAgencyCode = agency,
            SourceLoanId = sourceLoanId,
            SourceAccountNumber = sourceAccountNumber,
            LenderId = program.LenderId,
            LoanTypeCode = program.LoanTypeCode,
            LoanStatus = deferredType is null ? LoanStatuses.Active : LoanStatuses.Deferred,
            LoanStatusDate = item.LoanOpenDate!.Value,
            LoanOpenDate = item.LoanOpenDate.Value,
            OriginalPrincipalAmount = item.OriginalPrincipalAmount!.Value,
            AcademicPeriodStart = AcademicPeriods.TryParse(item.AcademicPeriodStart, out var periodStart) ? periodStart : null,
            AcademicPeriodEnd = AcademicPeriods.TryParse(item.AcademicPeriodEnd, out var periodEnd) ? periodEnd : null,
            PrincipalBalance = item.PrincipalBalance!.Value,
            InterestStartDate = item.InterestStartDate!.Value,
            // Copied from the program and kept: a later program change affects new loans only (Q-58).
            RateType = program.RateType,
            CurrentInterestRate = reference.RateFor(program, item.InterestStartDate.Value)!.Value,
            VariableRateScheduleId = program.RateType == RateTypes.Variable ? program.VariableRateScheduleId : null,
            NextPaymentDueDate = term?.FirstPaymentDueDate,
            PaymentDueDay = term is null ? null : (byte)term.FirstPaymentDueDate.Day,
            RepaymentTriggerDate = trigger,
            PaymentMethod = PaymentMethods.PaperBill, // borrowers sign up for ACH later, in this system (Q-13)
        };

        loan.Parties.Add(new LoanParty { Person = borrower, Role = PartyRoles.Borrower, Sequence = 1 });
        if (item.Cosigner is not null) loan.Parties.Add(new LoanParty { Person = found[1], Role = PartyRoles.Cosigner, Sequence = 1 });
        var sequence = (byte)1;
        foreach (var referencePerson in found.Skip(item.Cosigner is null ? 1 : 2))
            loan.Parties.Add(new LoanParty { Person = referencePerson, Role = PartyRoles.Reference, Sequence = sequence++ });

        db.Loans.Add(loan);
        // The Timeline (Q-136): the milestones of this load, written with the loan in the same save.
        var loadedOn = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        LoanTimeline.Add(db, loan, loadedOn, LoanEventTypes.Loaded,
            $"Loaded into {program.LoanProgramName}: principal {LoanTimeline.Money(loan.PrincipalBalance)}{(deferredType is null ? "" : ", loaded deferred")}",
            $"Program: {program.LoanTypeCode}\nOpened: {loan.LoanOpenDate:yyyy-MM-dd}\nInterest starts: {loan.InterestStartDate:yyyy-MM-dd}\nOriginal principal: {LoanTimeline.Money(loan.OriginalPrincipalAmount)}\nRate: {loan.CurrentInterestRate:0.######}% ({(loan.RateType == RateTypes.Variable ? "variable" : "fixed")})");
        if (term is not null) LoanTimeline.RecordTerm(db, loan, term, loadedOn, first: true);
        if (term is not null)
        {
            term.Loan = loan;
            db.PaymentTerms.Add(term);
        }
        if (deferredType is not null) // the first deferment starts on the interest start date and ends the day before repayment starts (R-76, R-81)
        {
            var first = new LoanDeferment
            {
                Loan = loan, DefermentTypeCode = deferredType, StartDate = loan.InterestStartDate, ExpectedEndDate = trigger!.Value.AddDays(-1),
                Status = DefermentStatuses.Open, Note = "Loaded deferred.",
            };
            db.LoanDeferments.Add(first);
            LoanTimeline.RecordDefermentBegan(db, loan, first, loadedOn);
        }
        // The opening principal, so the cash/non-cash check can explain the new loan's balance (Q-83).
        db.LoanTransactions.Add(new LoanTransaction
        {
            Loan = loan, TransactionType = TransactionTypes.Load, PrincipalChange = loan.PrincipalBalance, EffectiveDate = loan.LoanOpenDate,
        });
        await db.SaveChangesAsync(ct);

        // Loan → current term and term → loan point at each other, so the link is set in a second step. (A deferred loan has no term yet.)
        if (term is not null)
        {
            loan.CurrentPaymentTermId = term.PaymentTermId;
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);

        // Q-106: every loan joins its borrower's billing group. If that fails the loan is still loaded; the nightly billing job tries again.
        try { await groupAssigner.AssignAsync(loan.LoanId, ct); }
        catch (Exception ex) when (ex is Sls.Application.Editing.ValidationException or DbUpdateException)
        {
            logger.LogWarning(ex, "Loan {LoanNumber} was loaded but couldn't be put in a billing group yet", loan.LoanNumber);
        }

        return (new LoanLoadItemResult(sourceLoanId, LoanLoadStatuses.Loaded, loan.LoanNumber, borrower.AccountNumber, [],
            terms.Warnings, term is null ? null : new LoadedPaymentTerm(term.ExpectedPaymentAmount, term.NumberOfPayments, term.FirstPaymentDueDate)), loan.LoanId);
    }

    /// <summary>
    /// The person with this SSN if there is one, unchanged (Q-12: our data is kept), but only if the first and last
    /// name or the date of birth agree (Q-99); null when neither does. Otherwise a new person with a new account
    /// number. People without an SSN (some references) are always new.
    /// </summary>
    private async Task<Person?> FindOrAddPersonAsync(SlsDbContext db, NumberAssigner numbers, PersonDetails d, CancellationToken ct)
    {
        var ssn = d.Ssn?.Trim();
        byte[]? hash = string.IsNullOrEmpty(ssn) ? null : ssnHasher.Hash(ssn);
        if (hash is not null)
        {
            var existing = db.People.Local.FirstOrDefault(p => p.SsnHmac is not null && p.SsnHmac.SequenceEqual(hash))
                ?? await db.People.SingleOrDefaultAsync(p => p.SsnHmac == hash, ct);
            if (existing is not null) return SamePerson(existing, d) ? existing : null;
        }

        var person = new Person
        {
            AccountNumber = await numbers.NextAccountNumberAsync(ct),
            FirstName = d.FirstName!.Trim(),
            MiddleInitial = Blank(d.MiddleInitial),
            LastName = d.LastName!.Trim(),
            GenerationCode = Blank(d.GenerationCode),
            DateOfBirth = d.DateOfBirth,
            Ssn = ssn is null or "" ? null : protector.Protect(ssn),
            SsnHmac = hash,
            SsnLast4 = ssn is null or "" ? null : ssn[^4..],
            DriverLicenseNumber = d.DriverLicense is null ? null : protector.Protect(d.DriverLicense.Number!.Trim()),
            DriverLicenseState = d.DriverLicense?.State?.Trim(),
            Email = Blank(d.Email),
        };
        var first = true;
        foreach (var a in d.Addresses ?? [])
        {
            person.Addresses.Add(new PersonAddress
            {
                AddressType = a.Type?.Trim() ?? AddressTypes.Mailing,
                CountryCode = a.CountryCode?.Trim() ?? "US",
                AddressLine1 = a.Line1!.Trim(), AddressLine2 = Blank(a.Line2), AddressLine3 = Blank(a.Line3),
                City = a.City!.Trim(), StateProvince = Blank(a.StateProvince), PostalCode = Blank(a.PostalCode),
                IsPrimary = first,
            });
            first = false;
        }
        first = true;
        foreach (var ph in d.Phones ?? [])
        {
            person.Phones.Add(new PersonPhone { PhoneNumber = ph.Number!.Trim(), PhoneType = ph.Type?.Trim() ?? PhoneTypes.Mobile, IsPrimary = first });
            first = false;
        }
        db.People.Add(person);
        return person;
    }

    /// <summary>Q-99: the same first and last name (ignoring capitals, spaces, hyphens, apostrophes and periods), or the same date of birth.</summary>
    internal static bool SamePerson(Person onFile, PersonDetails sent) =>
        (NameKey(onFile.FirstName) == NameKey(sent.FirstName) && NameKey(onFile.LastName) == NameKey(sent.LastName) && NameKey(sent.LastName).Length > 0)
        || (onFile.DateOfBirth is { } born && sent.DateOfBirth == born);

    private static string NameKey(string? name) => string.Concat((name ?? "").Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value, int max) => value.Length > max ? value[..max] : value;
}
