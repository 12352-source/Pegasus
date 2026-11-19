using Sls.Domain;
using Sls.Infrastructure;

/// <summary>Lets the "activity" step save as a made-up staff member instead of SYSTEM, so the user activity reports have something to show.</summary>
sealed class StepUser : ICurrentUser
{
    public int UserId { get; set; } = AppUser.SystemUserId;
}
