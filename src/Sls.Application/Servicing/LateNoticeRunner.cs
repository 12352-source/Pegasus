using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sls.Application.Billing;
using Sls.Application.Mail;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <summary>One email or letter the late schedule made (or, in a dry run, would make) for one person.</summary>
public sealed record NoticeResult(string LoanNumber, int DaysLate, string ActionCode, string RoleCode, string Channel, string Status, string? Detail);

/// <summary>
/// Runs a loan's late-schedule contact steps (docs/02-data-model.md, "Late-schedule emails and letters", Q-86, Q-87, Q-149): re-arms the
/// steps the loan has fallen back below, fires the ones it has reached, sends the emails and makes the letters for the borrower and
/// cosigner, and tries a failed one once more. <c>CALL</c> steps only get their action row, for the staff call queue.
/// </summary>
internal sealed class LateNoticeRunner(IEmailSender email, IPrintFileStore printFiles, IConfiguration configuration, TimeProvider clock)
{
    public const string PrintFolderSetting = Letters.DisclosureService.PrintFolderSetting; // late letters go to the same print folder as disclosures (Q-48)
    private const int SystemUserId = AppUser.SystemUserId;

    private sealed record Recipient(Person Person, string RoleCode);

    public async Task<List<NoticeResult>> RunAsync(SlsDbContext db, Loan loan, RepaymentSchedule schedule, List<LoanProgramDelinquencyStep> steps,
        bool delinquent, int daysPastDue, bool held, DateOnly asOf, bool dryRun, CancellationToken ct)
    {
        var results = new List<NoticeResult>();
        var effective = delinquent ? daysPastDue : 0; // a loan that isn't delinquent counts as 0 days late, so every step is re-armed (Q-111)
        var stepById = steps.ToDictionary(s => s.DelinquencyStepId);
        var actions = await db.LoanDelinquencyActions.Where(a => a.LoanId == loan.LoanId && a.CountsAsFired).ToListAsync(ct);

        // Re-arm: a step the loan has fallen back below can fire again later. One still waiting for staff is cancelled.
        foreach (var a in actions.Where(a => stepById.TryGetValue(a.DelinquencyStepId, out var s) && s.DaysLate > effective))
        {
            a.CountsAsFired = false;
            if (a.Status == DelinquencyActionStatuses.Pending) a.Status = DelinquencyActionStatuses.Cancelled;
        }

        // A call nobody answered the first time goes back in the call queue, once (Q-87, Q-150): the night after, while the loan is still late.
        if (delinquent && !held)
            foreach (var a in actions.Where(a => a.CountsAsFired && a.ActionCode == DelinquencyActionCodes.Call
                         && a.Status == DelinquencyActionStatuses.Failed && a.AttemptCount == 1))
                a.Status = DelinquencyActionStatuses.Pending;

        // Fire: each active contact step the loan has reached and that isn't already done.
        var newActions = new List<LoanDelinquencyAction>();
        if (delinquent && !held)
        {
            var done = actions.Where(a => a.CountsAsFired).Select(a => a.DelinquencyStepId).ToHashSet();
            foreach (var step in steps.Where(s => s.IsActive && s.ActionCode is DelinquencyActionCodes.Email or DelinquencyActionCodes.Call or DelinquencyActionCodes.Letter
                         && s.DaysLate <= effective && !done.Contains(s.DelinquencyStepId)).OrderBy(s => s.DaysLate))
                newActions.Add(new LoanDelinquencyAction
                {
                    LoanId = loan.LoanId, DelinquencyStepId = step.DelinquencyStepId, ActionCode = step.ActionCode, DelinquencyDueDate = loan.NextPaymentDueDate!.Value,
                    DaysLateWhenTriggered = daysPastDue, TriggeredDate = asOf, Status = DelinquencyActionStatuses.Pending, CountsAsFired = true, AttemptCount = 0,
                });
        }
        if (!dryRun)
        {
            db.LoanDelinquencyActions.AddRange(newActions);
            await db.SaveChangesAsync(ct); // the re-armed rows, and an id for each new action
        }
        if (held) return results;

        // Make: new actions, ones an earlier run didn't finish, and failed ones due their one retry (Q-87).
        static bool Contact(LoanDelinquencyAction a) => a.ActionCode is DelinquencyActionCodes.Email or DelinquencyActionCodes.Letter;
        var todo = actions.Where(a => a.CountsAsFired && Contact(a) && (a.Status == DelinquencyActionStatuses.Pending
                || (a.Status == DelinquencyActionStatuses.Failed && a.AttemptCount == 1)))
            .Concat(newActions.Where(Contact)).ToList();
        if (todo.Count == 0) return results;

        var recipients = (await db.LoanParties.AsNoTracking().Include(p => p.Person).ThenInclude(p => p.Addresses)
                .Where(p => p.LoanId == loan.LoanId && (p.Role == PartyRoles.Borrower || p.Role == PartyRoles.Cosigner)).ToListAsync(ct))
            .OrderBy(p => p.Role).Select(p => new Recipient(p.Person, p.Role)).ToList(); // B before C
        var lender = await db.Lenders.AsNoTracking().SingleAsync(l => l.LenderId == loan.LenderId, ct);
        var scheduled = schedule.AmountDue(loan.NextPaymentDueDate!.Value);
        foreach (var action in todo)
            results.AddRange(await DeliverAsync(db, loan, lender, scheduled, action, stepById[action.DelinquencyStepId], recipients, daysPastDue, asOf, dryRun, ct));
        return results;
    }

    private async Task<List<NoticeResult>> DeliverAsync(SlsDbContext db, Loan loan, Lender lender, decimal scheduled, LoanDelinquencyAction action,
        LoanProgramDelinquencyStep step, List<Recipient> recipients, int daysPastDue, DateOnly asOf, bool dryRun, CancellationToken ct)
    {
        var results = new List<NoticeResult>();
        var isEmail = action.ActionCode == DelinquencyActionCodes.Email;
        var channel = isEmail ? CorrespondenceChannels.Email : CorrespondenceChannels.LateLetter;
        var retry = action.Status == DelinquencyActionStatuses.Failed;
        NoticeResult Result(string role, string status, string? detail) => new(loan.LoanNumber, step.DaysLate, action.ActionCode, role, channel, status, detail);

        var template = step.TemplateCode is null ? null
            : await db.CorrespondenceTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.TemplateCode == step.TemplateCode, ct);
        var templateProblem = template is null ? $"The step has no template, or template {step.TemplateCode} isn't on file."
            : !template.IsActive ? $"Template {template.TemplateCode} is inactive."
            : template.Channel != channel ? $"Template {template.TemplateCode} isn't {(isEmail ? "an email" : "a late letter")} template."
            : isEmail ? (string.IsNullOrWhiteSpace(template.Body) ? $"Template {template.TemplateCode} has no text." : null)
            : template.PdfTemplate is { Length: > 0 } ? null : $"Template {template.TemplateCode} has no PDF.";
        if (templateProblem is not null)
        {
            if (!dryRun)
            {
                (action.Status, action.AttemptCount, action.Notes) = (DelinquencyActionStatuses.Failed, 2, templateProblem); // a setup problem: staff fix it, no retry
                await db.SaveChangesAsync(ct);
            }
            return [Result("-", DeliveryStatuses.Failed, templateProblem)];
        }

        var existing = dryRun || action.LoanDelinquencyActionId == 0
            ? []
            : await db.LoanDelinquencyDeliveries.Where(d => d.LoanDelinquencyActionId == action.LoanDelinquencyActionId && d.Channel == channel).ToListAsync(ct);
        var finalStatus = existing.ToDictionary(d => d.PersonId, d => d.Status);
        var notes = new List<string>();
        foreach (var r in recipients)
        {
            var delivery = existing.FirstOrDefault(d => d.PersonId == r.Person.PersonId);
            if (delivery is { Status: not DeliveryStatuses.Failed }) continue; // already sent or skipped; only a failure is tried again
            var (status, detail, letterId) = isEmail
                ? await SendEmailAsync(template!, r, loan, lender, scheduled, daysPastDue, asOf, dryRun, ct)
                : await MakeLetterAsync(db, template!, r, loan, lender, scheduled, action, daysPastDue, asOf, dryRun, ct);
            results.Add(Result(r.RoleCode, status, detail));
            finalStatus[r.Person.PersonId] = status;
            notes.Add($"{(r.RoleCode == PartyRoles.Borrower ? "Borrower" : "Cosigner")}: {status.ToLowerInvariant()}{(detail is null ? "" : $" ({detail})")}");
            if (dryRun) continue;
            if (delivery is null)
            {
                delivery = new LoanDelinquencyDelivery { Action = action, PersonId = r.Person.PersonId, RoleCode = r.RoleCode, Channel = channel };
                db.LoanDelinquencyDeliveries.Add(delivery);
            }
            (delivery.Status, delivery.Detail, delivery.GeneratedLetterId, delivery.AttemptedAtUtc) =
                (status, detail is { Length: > 300 } ? detail[..300] : detail, letterId, clock.GetUtcNow().UtcDateTime);
        }
        if (dryRun) return results;

        // Failed: someone couldn't be reached by a send that may work next time. Done: at least one went. Nobody reachable: failed, no retry.
        if (finalStatus.Values.Any(s => s == DeliveryStatuses.Failed)) (action.Status, action.AttemptCount) = (DelinquencyActionStatuses.Failed, (byte)(retry ? 2 : 1));
        else if (finalStatus.Values.Any(s => s == DeliveryStatuses.Sent))
            (action.Status, action.AttemptCount, action.CompletedDate, action.CompletedByUserId, action.Outcome) =
                (DelinquencyActionStatuses.Done, (byte)(retry ? 2 : 1), asOf, SystemUserId, "SENT");
        else (action.Status, action.AttemptCount) = (DelinquencyActionStatuses.Failed, (byte)2);
        if (notes.Count > 0)
        {
            var text = string.Join(". ", notes);
            action.Notes = retry && action.Notes is { Length: > 0 } first ? $"{first} | Retry: {text}" : text;
            if (action.Notes.Length > 1000) action.Notes = action.Notes[..1000];
        }
        await db.SaveChangesAsync(ct);
        return results;
    }

    private async Task<(string Status, string? Detail, int? LetterId)> SendEmailAsync(CorrespondenceTemplate template, Recipient r, Loan loan, Lender lender,
        decimal scheduled, int daysPastDue, DateOnly asOf, bool dryRun, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Person.Email)) return (DeliveryStatuses.Skipped, "No email address on file", null);
        if (dryRun) return (DeliveryStatuses.Sent, "would be sent", null);
        var values = Values(loan, lender, r.Person, r.RoleCode, Address(r.Person), scheduled, daysPastDue, asOf);
        var result = await email.SendAsync(new EmailMessage(r.Person.Email.Trim(), LateNoticeRules.Render(template.Subject ?? "", values), LateNoticeRules.Render(template.Body ?? "", values)), ct);
        return result.Sent ? (DeliveryStatuses.Sent, null, null) : (DeliveryStatuses.Failed, result.Problem, null);
    }

    private async Task<(string Status, string? Detail, int? LetterId)> MakeLetterAsync(SlsDbContext db, CorrespondenceTemplate template, Recipient r, Loan loan, Lender lender,
        decimal scheduled, LoanDelinquencyAction action, int daysPastDue, DateOnly asOf, bool dryRun, CancellationToken ct)
    {
        var address = Address(r.Person);
        if (address is null) return (DeliveryStatuses.Skipped, "No mailing address on file", null);
        if (address.ReturnedMailCode != ReturnedMailCodes.None)
            return (DeliveryStatuses.Skipped, $"The address is marked {address.ReturnedMailCode.ToLowerInvariant()} mail", null);
        if (dryRun) return (DeliveryStatuses.Sent, "would be made", null);

        byte[] pdf;
        try
        {
            var values = Values(loan, lender, r.Person, r.RoleCode, address, scheduled, daysPastDue, asOf);
            pdf = BillPdf.Fill(template.PdfTemplate!, [(values, Enumerable.Range(0, BillPdf.PageCount(template.PdfTemplate!)).ToList())]);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException)
        {
            return (DeliveryStatuses.Failed, "The letter couldn't be made: " + ex.Message, null);
        }

        if (configuration[PrintFolderSetting] is { Length: > 0 } folder)
        {
            try { await printFiles.WriteAsync(folder, $"{asOf:yyyy-MM-dd}_LATE_{lender.LenderCode}_{r.Person.AccountNumber}_{action.LoanDelinquencyActionId}.pdf", pdf, ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (DeliveryStatuses.Failed, "It couldn't be written to the print folder: " + ex.Message, null);
            }
        }
        var letter = new GeneratedLetter
        {
            LoanId = loan.LoanId, PersonId = r.Person.PersonId, TemplateCode = template.TemplateCode, TemplateVersion = template.Version,
            LoanDelinquencyActionId = action.LoanDelinquencyActionId, PersonAddressId = address.PersonAddressId,
            GeneratedAtUtc = clock.GetUtcNow().UtcDateTime, PdfContent = pdf, PrintStatus = PrintStatuses.Ready,
        };
        db.GeneratedLetters.Add(letter);
        await db.SaveChangesAsync(ct);
        return (DeliveryStatuses.Sent, null, letter.GeneratedLetterId);
    }

    private static PersonAddress? Address(Person person) => person.Addresses.FirstOrDefault(a => a.IsPrimary) ?? person.Addresses.FirstOrDefault();

    /// <summary>The merge fields (docs/02-data-model.md): none holds an SSN, driver license or bank number.</summary>
    private static Dictionary<string, string?> Values(Loan loan, Lender lender, Person person, string roleCode, PersonAddress? address,
        decimal scheduled, int daysPastDue, DateOnly asOf) => new(StringComparer.Ordinal)
    {
        ["AccountNumber"] = person.AccountNumber, ["LoanNumber"] = loan.LoanNumber, ["RoleCode"] = roleCode, ["SourceAccountNumber"] = loan.SourceAccountNumber,
        ["FirstName"] = person.FirstName, ["MiddleInitial"] = person.MiddleInitial, ["LastName"] = person.LastName,
        ["AddressLine1"] = address?.AddressLine1, ["AddressLine2"] = address?.AddressLine2, ["AddressLine3"] = address?.AddressLine3,
        ["City"] = address?.City, ["StateProvince"] = address?.StateProvince, ["PostalCode"] = address?.PostalCode, ["Country"] = address?.CountryCode,
        ["LenderName"] = lender.LenderName, ["BorrowerCallCenterPhone"] = lender.BorrowerCallCenterPhone,
        ["NextPaymentDueDate"] = BillRules.Date(loan.NextPaymentDueDate!.Value), ["ScheduledPayment"] = BillRules.Money(scheduled),
        ["AmountPastDue"] = BillRules.Money(loan.AmountPastDue), ["DaysPastDue"] = daysPastDue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["LateFeeAmount"] = BillRules.Money(Math.Max(0m, loan.LateFeeAssessed - loan.LateFeePaid - loan.LateFeeWaived)),
        ["OtherFeesAmount"] = BillRules.Money(Math.Max(0m, loan.OtherFeesOwed)),
        ["PrincipalBalance"] = BillRules.Money(loan.PrincipalBalance), ["InterestAccrued"] = BillRules.Money(InterestMath.ToCents(loan.InterestAccrued)),
        ["TodayDate"] = BillRules.Date(asOf),
    };
}
