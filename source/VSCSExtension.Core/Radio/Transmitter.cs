namespace VSCSExtension.Core.Radio;

/// <summary>
/// Transmissions the UIs begin and end. The controller transmits while any UI has begun one and not ended it, so two
/// devices can share it, and one that ends doesn't stop the other. The first UI to begin chooses where it transmits: on
/// the frequencies with TX on, or on one frequency alone.
/// </summary>
public sealed class Transmitter(IRadioProvider radio)
{
    // The UIs transmitting
    readonly HashSet<string> _clients = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// The UI <paramref name="clientId"/> begins transmitting, on one frequency alone if <paramref name="stationId"/> is
    /// given.
    /// </summary>
    public async Task Begin(string clientId, string? stationId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!_clients.Add(clientId) || _clients.Count > 1)
            {
                return;
            }

            try
            {
                await radio.BeginTransmitting(stationId, CancellationToken.None);
            }
            catch
            {
                // Not transmitting after all, so the next begin tries again
                _clients.Remove(clientId);
                throw;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// The UI <paramref name="clientId"/> ends transmitting. The transmission ends when no UI is transmitting.
    /// </summary>
    public async Task End(string clientId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_clients.Remove(clientId) && _clients.Count == 0)
            {
                await radio.EndTransmitting(CancellationToken.None);
            }
        }
        finally
        {
            _lock.Release();
        }
    }
}
