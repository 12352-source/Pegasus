using Microsoft.AspNetCore.Components;
using Sls.Application.Editing;
using Sls.Application.Security;

namespace Sls.Web.Components.Shared;

/// <summary>
/// Common plumbing for the one-page-per-table maintenance pages (docs/05-website-pages.md): the
/// signed-in user's permissions, the page access check, and turning refused saves into messages.
/// Hiding and locking fields here is for convenience; PermissionGuard enforces the rules on save.
/// </summary>
public abstract class MaintenancePage : ComponentBase
{
    [Inject] protected IFieldPermissionService Permissions { get; set; } = null!;

    protected PermissionSet Perms { get; private set; } = PermissionSet.NoAccess(0);
    protected bool Loaded { get; private set; }
    protected string? Error { get; set; }
    protected string? Message { get; set; }
    protected IReadOnlyList<string> Problems { get; set; } = [];

    /// <summary>The page name used in <see cref="FieldCatalog"/>, e.g. "Lenders".</summary>
    protected abstract string PageName { get; }

    protected bool CanViewPage => Perms.CanViewPage(PageName);

    protected override async Task OnInitializedAsync()
    {
        Perms = await Permissions.GetForCurrentUserAsync();
        if (CanViewPage) await LoadAsync();
        Loaded = true;
    }

    protected abstract Task LoadAsync();

    protected void ClearFeedback()
    {
        Error = Message = null;
        Problems = [];
    }

    /// <summary>Runs a save or delete, showing why it was refused if it was.</summary>
    protected async Task<bool> Run(Func<Task> action)
    {
        ClearFeedback();
        Perms = await Permissions.GetForCurrentUserAsync(); // an administrator may have changed them
        try
        {
            await action();
            return true;
        }
        catch (ValidationException ex) when (ex.Problems.Count > 1)
        {
            Error = "Not saved. Please fix the following:";
            Problems = ex.Problems;
        }
        catch (Exception ex) when (ex is ValidationException or FieldPermissionException or ArgumentException)
        {
            Error = ex.Message;
        }
        return false;
    }
}
