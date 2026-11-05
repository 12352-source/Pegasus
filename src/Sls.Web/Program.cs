using Microsoft.Extensions.Hosting.WindowsServices;
using Sls.Application;
using Sls.Infrastructure;
using Sls.Web.Components;
using Sls.Web.Security;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // A Windows service starts in System32; its settings files and pages sit next to the program.
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : default,
});
// The helmsdev02 test copy reads its secrets from a file only administrators and its service account can open
// (deploy/install-test-site.ps1 sets SecretsFile). Developers use user secrets instead.
if (builder.Configuration["SecretsFile"] is { Length: > 0 } secretsFile)
    builder.Configuration.AddJsonFile(secretsFile, optional: false, reloadOnChange: false);

var connectionString = builder.Configuration.GetConnectionString("Sls")
    ?? throw new InvalidOperationException("Connection string 'Sls' is not configured.");

// Security first: it registers the signed-in user that the database layer stamps and audits.
builder.Services.AddSlsWebSecurity(builder.Configuration, builder.Environment);
// Encryption keys shared through the database; only a developer's PC may do without (docs/03, "Encryption keys").
var keyRingCertificate = SharedKeyRing.LoadCertificate(builder.Configuration, required: !builder.Environment.IsDevelopment());
builder.Services.AddSlsInfrastructure(connectionString, keyRingCertificate);
builder.Services.AddSlsApplication();
// The how-to guides: docs/help in the repo on a developer's PC (edits show at once), else the copy next to the site.
var repoHelp = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "docs", "help"));
var helpFolder = builder.Environment.IsDevelopment() && Directory.Exists(repoHelp) ? repoHelp : Path.Combine(AppContext.BaseDirectory, "help");
builder.Services.AddSingleton(new Sls.Application.Help.HelpLibrary(
    Directory.Exists(helpFolder) ? new Microsoft.Extensions.FileProviders.PhysicalFileProvider(helpFolder) : new Microsoft.Extensions.FileProviders.NullFileProvider()));

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
// Lets the helmsdev02 test copy run as a Windows service; does nothing when started any other way.
builder.Services.AddWindowsService();

var app = builder.Build();

app.UseDevelopmentSignInGuard();

// Detailed error pages only for the developer on their own machine (development sign-in); anyone else
// gets the plain error page, so a shared copy doesn't show code or data in its errors.
if (!app.Environment.IsDevelopment() || !app.Configuration.UsesDevelopmentSignIn())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseWindowsAccessDeniedPage();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();
// The how-to guides' pictures (docs/help/images): screenshots made with sample data only.
app.MapGet("/" + Sls.Application.Help.HelpLibrary.ImageUrlPrefix + "{name}", (string name, Sls.Application.Help.HelpLibrary help) =>
    help.Image(name) is { } png ? Results.File(png, "image/png") : Results.NotFound());
if (app.Configuration.UsesEntraId()) app.MapControllers();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
