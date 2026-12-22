namespace VSCSExtension.Core.Radio;

/// <summary>
/// Push to talk from the UIs. The controller transmits while any UI holds it down, so two devices can share it, and
/// one that lets go doesn't stop the other.
/// </summary>
public sealed class PushToTalk(IRadioProvider radio)
{
    // The UIs holding push to talk down
    readonly HashSet<string> _holders = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>The UI <paramref name="clientId"/> pressed push to talk, or let go of it.</summary>
    public async Task Set(string clientId, bool pressed, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var wasHeld = _holders.Count > 0;
            if (pressed) _holders.Add(clientId);
            else _holders.Remove(clientId);

            var held = _holders.Count > 0;
            if (held != wasHeld)
            {
                try
                {
                    await radio.SetPushToTalk(held, CancellationToken.None);
                }
                catch when (pressed)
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
    public Task Release(string clientId) => Set(clientId, false, CancellationToken.None);
}
