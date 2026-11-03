namespace Sls.Web.Security;

/// <summary>Claims added at sign-in from the AppUser row.</summary>
public static class SlsClaims
{
    public const string UserId = "sls_user_id";
    public const string DisplayName = "sls_display_name";
    public const string IsAdmin = "sls_is_admin";

    /// <summary>Entra ID's object id claim (as mapped by ASP.NET Core) and its short form.</summary>
    public const string EntraObjectId = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    public const string EntraObjectIdShort = "oid";
}

public static class SlsPolicies
{
    public const string Admin = "SlsAdmin";
}
