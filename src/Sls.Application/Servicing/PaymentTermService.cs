using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record LoanTerms(int LoanId, string LoanNumber, int? CurrentPaymentTermId, byte[] LoanRowVersion,
    decimal MinimumPayment, int MaximumTermMonths, IReadOnlyList<PaymentTerm> Terms);

/// <summary>The Payment Terms page, also a tab on the Loans page: a loan's terms and which is current.</summary>
public class PaymentTermService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public async Task<int?> FindLoanIdAsync(string loanNumber, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Loans.Where(l => l.LoanNumber == loanNumber.Trim()).Select(l => (int?)l.LoanId).SingleOrDefaultAsync(ct);
    }

    /// <summary>The loan's terms, newest effective date first.</summary>
    public async Task<LoanTerms?> GetAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Where(l => l.LoanId == loanId)
            .Select(l => new { l.LoanId, l.LoanNumber, l.CurrentPaymentTermId, l.RowVersion, l.Program.MinimumPaymentAmount, l.Program.MaximumRepaymentTermMonths })
            .SingleOrDefaultAsync(ct);
        if (loan is null) return null;
        var terms = await db.PaymentTerms.AsNoTracking().Where(t => t.LoanId == loanId)
            .OrderByDescending(t => t.EffectiveDate).ThenByDescending(t => t.PaymentTermId).ToListAsync(ct);
        return new LoanTerms(loan.LoanId, loan.LoanNumber, loan.CurrentPaymentTermId, loan.RowVersion,
            loan.MinimumPaymentAmount, loan.MaximumRepaymentTermMonths, terms);
    }

    /// <summary>Adds the term when its id is 0. Optionally makes it the loan's current term in the same save.</summary>
    public async Task<int> SaveAsync(PaymentTerm edited, bool makeCurrent, byte[]? loanRowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var isNew = edited.PaymentTermId == 0;
        var term = isNew ? new PaymentTerm() : await db.PaymentTerms.FindAsync([edited.PaymentTermId], ct)
            ?? throw new ValidationException("This payment term has been deleted.");
        var entry = isNew ? db.PaymentTerms.Add(term) : db.Entry(term);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var program = await db.Loans.Where(l => l.LoanId == term.LoanId).Select(l => l.Program).SingleOrDefaultAsync(ct)
            ?? throw new ValidationException("This loan has been deleted.");
        var problems = new List<string>();
        if (term.ExpectedPaymentAmount <= 0) problems.Add("Expected payment must be more than 0.");
        else if (term.ExpectedPaymentAmount < program.MinimumPaymentAmount)
            problems.Add($"Expected payment can't be less than the program's minimum of {program.MinimumPaymentAmount:C}.");
        if (term.NumberOfPayments < 1) problems.Add("Number of payments must be at least 1.");
        else if (term.NumberOfPayments > program.MaximumRepaymentTermMonths)
            problems.Add($"Number of payments can't be more than the program's maximum of {program.MaximumRepaymentTermMonths}.");
        if (term.FirstPaymentDueDate.Day > DueDates.LastDueDay) problems.Add("First payment due date must be on day 1 to 28 of the month.");
        if (term.FirstPaymentDueDate < term.EffectiveDate) problems.Add("First payment due date can't be before the effective date.");
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EntityEditing.SaveAsync(db, ct);
        if (makeCurrent) await SetCurrentAsync(db, term.LoanId, term.PaymentTermId, loanRowVersion, ct);
        await tx.CommitAsync(ct);
        return term.PaymentTermId;
    }

    public async Task SetCurrentAsync(int loanId, int paymentTermId, byte[] loanRowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await SetCurrentAsync(db, loanId, paymentTermId, loanRowVersion, ct);
    }

    private static async Task SetCurrentAsync(SlsDbContext db, int loanId, int paymentTermId, byte[]? loanRowVersion, CancellationToken ct)
    {
        if (!await db.PaymentTerms.AnyAsync(t => t.PaymentTermId == paymentTermId && t.LoanId == loanId, ct))
            throw new ValidationException("That payment term isn't on this loan.");
        var loan = await db.Loans.SingleAsync(l => l.LoanId == loanId, ct);
        if (loanRowVersion is not null) db.Entry(loan).Property(l => l.RowVersion).OriginalValue = loanRowVersion;
        loan.CurrentPaymentTermId = paymentTermId;
        await EntityEditing.SaveAsync(db, ct);
    }
}
