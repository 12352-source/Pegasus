namespace Sls.Application.JobRuns;

/// <summary>
/// Tells the status light to look again (one per signed-in browser tab): the Job Runs page raises it after a run is marked reviewed, so the light changes at once
/// instead of at its next refresh.
/// </summary>
public sealed class JobStatusSignal
{
    public event Action? Changed;

    public void Raise() => Changed?.Invoke();
}
