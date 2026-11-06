using Sls.Application.AccountAccess;
using Sls.Application.Editing;

namespace Sls.Api;

/// <summary>
/// The Account Access API (docs/04-loan-load-api.md, "Account access", Q-101): for a borrower portal or the
/// agency's own system. Every route only reaches loans the key's agency sent; anything else is 404.
/// </summary>
public static class AccountAccessEndpoints
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/v1").WithTags("Account access");

        api.MapGet("/loans/{loanNumber}", (string loanNumber, HttpContext http, AccountAccessService accounts, CancellationToken ct) =>
                Run(http, () => accounts.GetLoanAsync(Caller(http), loanNumber, ct)))
            .RequireAuthorization(ApiAccess.ViewAccounts)
            .WithName("GetLoan")
            .WithSummary("A loan by loan number: rate, payoff today, daily interest, next payment due and the last 10 payments")
            .Produces<LoanAccountView>().ProducesRefusals();

        api.MapGet("/loans", (string sourceLoanId, HttpContext http, AccountAccessService accounts, CancellationToken ct) =>
                Run(http, () => accounts.GetLoanBySourceIdAsync(Caller(http), sourceLoanId, ct)))
            .RequireAuthorization(ApiAccess.ViewAccounts)
            .WithName("GetLoanBySourceId")
            .WithSummary("The same, found by your own loan ID (the sourceLoanId it was loaded with)")
            .Produces<LoanAccountView>().ProducesRefusals();

        api.MapGet("/people/{accountNumber}", (string accountNumber, HttpContext http, AccountAccessService accounts, CancellationToken ct) =>
                Run(http, () => accounts.GetPersonAsync(Caller(http), accountNumber, ct)))
            .RequireAuthorization(ApiAccess.ViewAccounts)
            .WithName("GetPerson")
            .WithSummary("A person's contact details and which of your loans they're on")
            .Produces<PersonContactView>().ProducesRefusals();

        api.MapPatch("/people/{accountNumber}/contact",
                (string accountNumber, ContactUpdateRequest? request, HttpContext http, AccountAccessService accounts, ApiActingUser actor, CancellationToken ct) =>
                    Run(http, () => accounts.UpdateContactAsync(ActAsKey(http, actor), accountNumber, request, ct)))
            .RequireAuthorization(ApiAccess.UpdateContact)
            .WithName("UpdateContact")
            .WithSummary("Change a person's email, primary mailing address and/or phones. Leave a part out to keep it")
            .Produces<PersonContactView>().ProducesRefusals()
            .Produces(StatusCodes.Status400BadRequest);

        api.MapPost("/loans/{loanNumber}/ach",
                (string loanNumber, AchSignUpRequest? request, HttpContext http, AccountAccessService accounts, ApiActingUser actor, CancellationToken ct) =>
                    Run(http, () => accounts.SignUpAchAsync(ActAsKey(http, actor), loanNumber, request, ct)))
            .RequireAuthorization(ApiAccess.UpdateAch)
            .WithName("SignUpAch")
            .WithSummary("Put a loan on ACH, or change its bank account, with the borrower's online consent")
            .Produces<LoanAccountView>().ProducesRefusals()
            .Produces(StatusCodes.Status400BadRequest);

        api.MapPost("/loans/{loanNumber}/ach/stop",
                (string loanNumber, AchStopRequest? request, HttpContext http, AccountAccessService accounts, ApiActingUser actor, CancellationToken ct) =>
                    Run(http, () => accounts.StopAchAsync(ActAsKey(http, actor), loanNumber, request, ct)))
            .RequireAuthorization(ApiAccess.UpdateAch)
            .WithName("StopAch")
            .WithSummary("Take a loan off ACH at the borrower's request: back to paper bills")
            .Produces<LoanAccountView>().ProducesRefusals()
            .Produces(StatusCodes.Status400BadRequest);
    }

    private static AccountCaller Caller(HttpContext http) => AccountCaller.From(ApiKeyAuthenticationHandler.ClientOf(http));

    /// <summary>The rest of this request is saved and audited as the key's own user, never as SYSTEM.</summary>
    private static AccountCaller ActAsKey(HttpContext http, ApiActingUser actor)
    {
        var caller = Caller(http);
        actor.ActAs(caller.AppUserId ?? throw new InvalidOperationException(
            "This API key has an update switch on but no user of its own. Run --set-api-access for it again."));
        return caller;
    }

    /// <summary>null → 404; a refused request → 400 with the same { errors: [{ field, message }] } shape as the loan load.</summary>
    private static async Task<IResult> Run<T>(HttpContext http, Func<Task<T?>> action) where T : class
    {
        try
        {
            return await action() is { } result ? Results.Ok(result) : Results.NotFound();
        }
        catch (AccountRequestException ex)
        {
            return Results.BadRequest(new { errors = ex.Errors });
        }
        catch (ValidationException ex)
        {
            return Results.BadRequest(new { errors = ex.Problems.Select(p => new { field = "", message = p }) });
        }
        catch (UnauthorizedAccessException)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
    }
}

internal static class AccountAccessOpenApi
{
    /// <summary>401 no or bad key, 403 the key's switch is off, 404 not one of the key's agency's loans or people.</summary>
    public static RouteHandlerBuilder ProducesRefusals(this RouteHandlerBuilder b) =>
        b.Produces(StatusCodes.Status401Unauthorized).Produces(StatusCodes.Status403Forbidden).Produces(StatusCodes.Status404NotFound);
}
