using Sls.Application;
using Sls.Infrastructure;
using Sls.Web.Components;
using Sls.Web.Security;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Sls")
    ?? throw new InvalidOperationException("Connection string 'Sls' is not configured.");

// Security first: it registers the signed-in user that the database layer stamps and audits.
builder.Services.AddSlsWebSecurity(builder.Configuration, builder.Environment);
builder.Services.AddSlsInfrastructure(connectionString);
builder.Services.AddSlsApplication();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();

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
if (app.Configuration.UsesEntraId()) app.MapControllers();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
