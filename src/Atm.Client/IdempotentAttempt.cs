namespace Atm.Client;

/// <summary>
/// Hands out one idempotency key per user intent. The same request (same fingerprint) keeps its key
/// until a definite answer arrives, so a retry after an unknown outcome is recognised by the server
/// as a repeat. Editing the form, or finishing an attempt, starts a new intent with a new key.
/// </summary>
public sealed class IdempotentAttempt
{
    private Guid _key;
    private string? _fingerprint;

    /// <param name="fingerprint">Identifies the request, e.g. "deposit|accountId|25.00".</param>
    public Guid KeyFor(string fingerprint)
    {
        if (_fingerprint != fingerprint)
        {
            _key = Guid.NewGuid();
            _fingerprint = fingerprint;
        }
        return _key;
    }

    /// <summary>Call after a definite answer (success, or a clear rejection). The next submit is a new intent.</summary>
    public void Complete() => _fingerprint = null;
}
