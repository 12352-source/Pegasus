namespace Sls.Application.Security;

/// <summary>
/// Lets one save change fields the user can only view, when the change follows from something they
/// may do: a new loan status also sets its status date; ACH sign-up also lowers the rate. The service
/// checks the user's permission for the action itself before allowing it. Changes are still audited
/// under the user. Scoped: one per request or website circuit.
/// </summary>
public sealed class SaveAllowances
{
    private readonly HashSet<FieldKey> _allowed = [];

    public bool Allows(FieldKey key) => _allowed.Contains(key);

    /// <summary>Allows the fields until the returned object is disposed: <c>using (allowances.Allow(...)) { save }</c>.</summary>
    public IDisposable Allow(params FieldKey[] keys)
    {
        var added = keys.Where(_allowed.Add).ToList();
        return new Release(() => added.ForEach(k => _allowed.Remove(k)));
    }

    private sealed class Release(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
