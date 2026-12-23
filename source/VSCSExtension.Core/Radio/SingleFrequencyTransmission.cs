namespace VSCSExtension.Core.Radio;

/// <summary>
/// The controller's radio, as <see cref="SingleFrequencyTransmission"/> switches it. Used on the radio's own thread
/// only, so nothing changes between two calls but what the calls change.
/// </summary>
public interface IRadioSwitchboard
{
    /// <summary>The IDs of the frequencies on the VSCS, in its order.</summary>
    IReadOnlyList<string> Frequencies { get; }

    /// <summary>Whether the frequency has TX on.</summary>
    bool IsTransmitOn(string frequencyId);

    /// <summary>True while the radio is keyed: by a PTT key, push to talk, or a single-frequency transmission.</summary>
    bool IsTransmitting { get; }

    /// <summary>Null if the controller may key the radio now, else why not (an observer, not connected).</summary>
    string? CannotTransmitReason { get; }

    /// <summary>
    /// Turns TX on on these frequencies and off on every other, as one change: the radio is never in a state between
    /// the two. TX on also turns RX on. Either everything changes, or, if it throws (a frequency not on the VSCS),
    /// nothing does.
    /// </summary>
    void SwitchTransmit(IReadOnlyCollection<string> frequencyIds);

    /// <summary>Keys the radio for a single-frequency transmission, or lets go of it.</summary>
    void SetKeyed(bool isKeyed);
}

/// <summary>
/// A transmission on one frequency alone: from <see cref="Begin"/> to <see cref="End"/>, the controller transmits on
/// that frequency only, and afterwards the TX they had comes back.
/// </summary>
/// <remarks>
/// <para>Call every method on the radio's own thread, where <see cref="IRadioSwitchboard"/> is used. The rules:</para>
/// <list type="bullet">
/// <item>Beginning turns TX on on the frequency and off on every other in one change, then keys the radio.</item>
/// <item>Ending lets go of the radio. When the transmission is over (a PTT key may still be down), the TX the
/// controller had before comes back in one change, on the frequencies still on the VSCS.</item>
/// <item>TX never moves while the controller is transmitting: beginning is refused, and giving back waits.</item>
/// <item>If TX was turned on anywhere else meanwhile (another UI, vatSys's own VSCS), that is the controller's choice
/// now, and nothing is given back.</item>
/// <item>One at a time.</item>
/// </list>
/// </remarks>
public sealed class SingleFrequencyTransmission
{
    string? _frequencyId;
    IReadOnlyList<string> _earlier = [];

    // Ended, waiting for the transmission to be over: the frequency it was on, and the TX to give back
    (string FrequencyId, IReadOnlyList<string> Earlier)? _givingBack;

    /// <summary>The frequency transmitted on alone now, or null.</summary>
    public string? FrequencyId => _frequencyId;

    /// <summary>Transmits on the frequency alone, until <see cref="End"/>.</summary>
    /// <exception cref="InvalidOperationException">Already transmitting on another frequency alone, or the controller
    /// cannot transmit now, or is transmitting already. Nothing changed.</exception>
    public void Begin(IRadioSwitchboard radio, string frequencyId)
    {
        if (_frequencyId == frequencyId)
            return;

        if (_frequencyId is not null)
            throw new InvalidOperationException("Already transmitting on another frequency");

        if (radio.CannotTransmitReason is { } reason)
            throw new InvalidOperationException(reason);

        if (radio.IsTransmitting)
            throw new InvalidOperationException("Already transmitting");

        // Begun again before the last one's TX came back: that is still the TX to give back
        var earlier = _givingBack?.Earlier ?? radio.Frequencies.Where(radio.IsTransmitOn).ToList();
        radio.SwitchTransmit([frequencyId]);
        _givingBack = null;
        _frequencyId = frequencyId;
        _earlier = earlier;

        try
        {
            radio.SetKeyed(true);
        }
        catch
        {
            End(radio, frequencyId);
            throw;
        }
    }

    /// <summary>
    /// Ends the transmission on <paramref name="frequencyId"/>: the radio at once, and the TX given back when the
    /// transmission is over. Nothing happens if it is not the frequency transmitted on alone.
    /// </summary>
    public void End(IRadioSwitchboard radio, string frequencyId)
    {
        if (_frequencyId != frequencyId || !LetGo(radio))
            return;

        if (!radio.IsTransmitting)
        {
            GiveBack(radio);
        }
    }

    /// <summary>Call when the radio's keying changes, with whether it was keyed then.</summary>
    public void OnTransmittingChanged(IRadioSwitchboard radio, bool isTransmitting)
    {
        if (isTransmitting || radio.IsTransmitting || _frequencyId is not null)
            return;

        GiveBack(radio);
    }

    /// <summary>When the radio stops: ends any transmission, and gives the TX back at once, even mid-transmission.</summary>
    public void Stop(IRadioSwitchboard radio)
    {
        LetGo(radio);
        GiveBack(radio);
    }

    bool LetGo(IRadioSwitchboard radio)
    {
        if (_frequencyId is not { } frequencyId)
            return false;

        _frequencyId = null;
        _givingBack = (frequencyId, _earlier);
        _earlier = [];
        radio.SetKeyed(false);
        return true;
    }

    void GiveBack(IRadioSwitchboard radio)
    {
        if (_givingBack is not { } givingBack)
            return;

        _givingBack = null;
        var (frequencyId, earlier) = givingBack;
        var frequencies = radio.Frequencies;
        if (frequencies.Any(id => id != frequencyId && radio.IsTransmitOn(id)))
            return;

        radio.SwitchTransmit(earlier.Where(frequencies.Contains).ToList());
    }
}
