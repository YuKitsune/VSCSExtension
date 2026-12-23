namespace VSCSExtension.Core.Radio;

/// <summary>
/// Transmissions on one frequency alone, from the UIs (<see cref="IRadioProvider.BeginTransmission"/>). One at a
/// time, and only the UI that began it ends it, so another UI's end, or an end with none begun, changes nothing.
/// </summary>
public sealed class SingleFrequencyTransmitter(IRadioProvider radio)
{
    // The UI that began the transmission, and its frequency
    (string ClientId, string StationId)? _owner;
    readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>The UI <paramref name="clientId"/> begins transmitting on <paramref name="stationId"/> alone.</summary>
    /// <exception cref="InvalidOperationException">Refused by the radio: nothing began.</exception>
    public async Task Begin(string clientId, string stationId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await radio.BeginTransmission(stationId, CancellationToken.None);
            _owner = (clientId, stationId);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>The UI <paramref name="clientId"/> ends its transmission on <paramref name="stationId"/>.</summary>
    public Task End(string clientId, string stationId) =>
        EndWhere(owner => owner.ClientId == clientId && owner.StationId == stationId);

    /// <summary>
    /// The UI <paramref name="clientId"/> has gone: its transmission ends, so a dropped tablet can't leave the
    /// controller transmitting.
    /// </summary>
    public Task Release(string clientId) => EndWhere(owner => owner.ClientId == clientId);

    async Task EndWhere(Func<(string ClientId, string StationId), bool> isOwner)
    {
        await _lock.WaitAsync();
        try
        {
            if (_owner is not { } owner || !isOwner(owner))
                return;

            _owner = null;
            await radio.EndTransmission(owner.StationId, CancellationToken.None);
        }
        finally
        {
            _lock.Release();
        }
    }
}
