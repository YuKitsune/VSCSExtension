namespace VSCSExtension.Core.Radio;

/// <summary>
/// Holding a frequency's Tx key from the UIs (<see cref="IRadioProvider.HoldTransmit"/>). One is held at a time, and
/// only the UI holding it lets go of it, so another UI's release, or a release with no hold, changes nothing.
/// </summary>
public sealed class TransmitHolds(IRadioProvider radio)
{
    // The UI holding a frequency's Tx key
    string? _holder;
    readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>The UI <paramref name="clientId"/> holds the Tx key of <paramref name="stationId"/>.</summary>
    /// <exception cref="InvalidOperationException">Refused by the radio: nothing is held.</exception>
    public async Task Hold(string clientId, string stationId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await radio.HoldTransmit(stationId, CancellationToken.None);
            _holder = clientId;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// The UI <paramref name="clientId"/> lets go of the Tx key it holds, if it holds one. Also when it has gone, so a
    /// dropped tablet can't leave the controller transmitting.
    /// </summary>
    public async Task Release(string clientId)
    {
        await _lock.WaitAsync();
        try
        {
            if (_holder != clientId)
                return;

            _holder = null;
            await radio.ReleaseTransmit(CancellationToken.None);
        }
        finally
        {
            _lock.Release();
        }
    }
}
