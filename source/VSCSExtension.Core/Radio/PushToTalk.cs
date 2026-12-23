namespace VSCSExtension.Core.Radio;

/// <summary>
/// Push to talk from the UIs. The controller transmits while any UI holds it down, so two devices can share it, and
/// one that lets go doesn't stop the other. The first UI to turn it on chooses where it transmits: on the frequencies
/// with TX on, or on one frequency alone.
/// </summary>
public sealed class PushToTalk(IRadioProvider radio)
{
    // The UIs holding push to talk down
    readonly HashSet<string> _holders = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// The UI <paramref name="clientId"/> turned push to talk on, on one frequency alone if
    /// <paramref name="stationId"/> is given, or off.
    /// </summary>
    public async Task Set(string clientId, bool isOn, string? stationId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var wasHeld = _holders.Count > 0;
            if (isOn) _holders.Add(clientId);
            else _holders.Remove(clientId);

            var isHeld = _holders.Count > 0;
            if (isHeld != wasHeld)
            {
                try
                {
                    await radio.SetPushToTalk(isHeld, isHeld ? stationId : null, CancellationToken.None);
                }
                catch when (isOn)
                {
                    // Not transmitting after all, so the next press tries again
                    _holders.Remove(clientId);
                    throw;
                }
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>The UI <paramref name="clientId"/> has gone: it lets go, so a dropped tablet can't leave the controller
    /// transmitting.</summary>
    public Task Release(string clientId) => Set(clientId, false, null, CancellationToken.None);
}
