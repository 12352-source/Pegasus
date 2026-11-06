using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.OpenApi.Models;
using Sls.Api;
using Sls.Application;
using Sls.Application.LoanLoad;
using Sls.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Sls")
    ?? throw new InvalidOperationException("Connection string 'Sls' is not configured.");
// Encryption keys shared through the database; only a developer's PC may do without (docs/03, "Encryption keys").
var keyRingCertificate = SharedKeyRing.LoadCertificate(builder.Configuration, required: !builder.Environment.IsDevelopment());
// Saves are SYSTEM's unless an account-access endpoint acts as the key's own user (Q-101). Registered first, so it wins.
builder.Services.AddScoped<ApiActingUser>();
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<ApiActingUser>());
builder.Services.AddSlsInfrastructure(connectionString, keyRingCertificate);
builder.Services.AddSlsApplication();

builder.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization(o =>
{
    // One policy per switch on the key (Q-101). A key without the switch gets 403.
    foreach (var access in ApiAccess.All)
        o.AddPolicy(access, p => p.RequireAuthenticatedUser().RequireClaim(ApiKeyAuthenticationHandler.AccessClaim, access));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "Pegasus API", Version = "v1",
        Description = "Loan Load API (docs/04-loan-load-api.md). Send your API key in the X-Api-Key header." });
    var scheme = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header, Name = ApiKeys.HeaderName,
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = ApiKeyAuthenticationHandler.SchemeName },
    };
    o.AddSecurityDefinition(ApiKeyAuthenticationHandler.SchemeName, scheme);
    o.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = [] });
});

var app = builder.Build();

// Command-line tasks: run one, print the result, and stop.
if (await CommandLine.RunAsync(app, args)) return;

// Fail at startup, not on the first loan, if the SSN matching key is missing.
app.Services.GetRequiredService<ISsnHasher>().Hash("000000000");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (SlsDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok("Healthy") : Results.Problem("Database unreachable"));

app.MapPost("/api/v1/loan-loads", async (LoanLoadRequest? request, ClaimsPrincipal caller, LoanLoadService loads, CancellationToken ct) =>
    {
        var problems = LoanLoadService.CheckBatch(request);
        if (problems.Count > 0) return Results.BadRequest(new { errors = problems });
        var clientId = int.Parse(caller.FindFirstValue(ApiKeyAuthenticationHandler.ClientIdClaim)!);
        return Results.Ok(await loads.LoadAsync(request!, clientId, ct));
    })
    .RequireAuthorization(ApiAccess.LoadLoans)
    .WithName("LoadLoans")
    .WithSummary("Load a batch of 1–500 new loans with their borrowers, cosigners and references")
    .Produces<LoanLoadResponse>()
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden);

AccountAccessEndpoints.Map(app);

app.Run();
