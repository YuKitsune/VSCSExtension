namespace VSCSExtension.Core.Radio;

/// <summary>
/// Push to talk from the UIs. The controller transmits while any UI holds it down, so two devices can share it, and
/// one that lets go doesn't stop the other. The first UI to begin chooses where it transmits: on the frequencies with
/// TX on, or on one frequency alone.
/// </summary>
public sealed class PushToTalk(IRadioProvider radio)
{
    // The UIs holding push to talk down
    readonly HashSet<string> _holders = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// The UI <paramref name="clientId"/> holds push to talk down, on one frequency alone if
    /// <paramref name="stationId"/> is given.
    /// </summary>
    public async Task Begin(string clientId, string? stationId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!_holders.Add(clientId) || _holders.Count > 1)
                return;

            try
            {
                await radio.BeginTransmitting(stationId, CancellationToken.None);
            }
            catch
            {
                // Not transmitting after all, so the next press tries again
                _holders.Remove(clientId);
                throw;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// The UI <paramref name="clientId"/> lets go of push to talk. The transmission ends when no UI holds it.
    /// </summary>
    public async Task End(string clientId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_holders.Remove(clientId) && _holders.Count == 0)
            {
                await radio.EndTransmitting(CancellationToken.None);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>The UI <paramref name="clientId"/> has gone: it lets go, so a dropped tablet can't leave the controller
    /// transmitting.</summary>
    public Task Release(string clientId) => End(clientId, CancellationToken.None);
}
