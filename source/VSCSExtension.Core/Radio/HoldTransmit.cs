namespace VSCSExtension.Core.Radio;

/// <summary>
/// The controller's radio, as <see cref="HoldTransmit"/> switches it. Used on the radio's own thread only, so nothing
/// changes between two calls but what the calls change.
/// </summary>
public interface IRadioSwitchboard
{
    /// <summary>The IDs of the frequencies on the VSCS, in its order.</summary>
    IReadOnlyList<string> Frequencies { get; }

    /// <summary>Whether the frequency has TX on.</summary>
    bool Transmits(string frequencyId);

    /// <summary>True while the radio is keyed: by a PTT key, push to talk, or a hold.</summary>
    bool Transmitting { get; }

    /// <summary>Null if the controller may key the radio now, else why not (an observer, not connected).</summary>
    string? CannotTransmit { get; }

    /// <summary>
    /// Turns TX on on these frequencies and off on every other, as one change: the radio is never in a state between
    /// the two. TX on also turns RX on. Either everything changes, or, if it throws (a frequency not on the VSCS),
    /// nothing does.
    /// </summary>
    void SwitchTransmit(IReadOnlyCollection<string> frequencyIds);

    /// <summary>Keys the radio for a hold, or lets go of it.</summary>
    void SetKeyed(bool keyed);
}

/// <summary>
/// Holding a frequency's Tx key: the controller transmits on that frequency alone until they let go, and the TX they
/// had comes back.
/// </summary>
/// <remarks>
/// <para>Call every method on the radio's own thread, where <see cref="IRadioSwitchboard"/> is used. The rules:</para>
/// <list type="bullet">
/// <item>Pressing turns TX on on the frequency and off on every other in one change, then keys the radio. Any
/// frequency on the VSCS, Guard and Unicom too.</item>
/// <item>Letting go lets go of the radio. When the transmission is over (a PTT key may still be down), the TX the
/// controller had before comes back in one change, on the frequencies still on the VSCS.</item>
/// <item>TX never moves while the controller is transmitting: pressing is refused, and giving back waits.</item>
/// <item>If TX was turned on anywhere else while held (another UI, vatSys's own VSCS), that is the controller's
/// choice now, and nothing is given back.</item>
/// <item>One frequency is held at a time.</item>
/// </list>
/// </remarks>
public sealed class HoldTransmit
{
    string? _held;
    IReadOnlyList<string> _earlier = [];

    // Let go of, waiting for the transmission to end: the frequency that was held, and the TX to give back
    (string Held, IReadOnlyList<string> Earlier)? _givingBack;

    /// <summary>The frequency held, or null.</summary>
    public string? Held => _held;

    /// <summary>Transmits on the frequency alone, until <see cref="Release"/>.</summary>
    /// <exception cref="InvalidOperationException">Another is held, or the controller cannot transmit now, or is
    /// transmitting already. Nothing changed.</exception>
    public void Press(IRadioSwitchboard radio, string frequencyId)
    {
        if (_held == frequencyId)
            return;

        if (_held is not null)
            throw new InvalidOperationException("Let go of the other Tx key first");

        if (radio.CannotTransmit is { } why)
            throw new InvalidOperationException(why);

        if (radio.Transmitting)
            throw new InvalidOperationException("Release push to talk first");

        // Pressed again before the last one's TX came back: that is still the TX to give back
        var earlier = _givingBack?.Earlier ?? radio.Frequencies.Where(radio.Transmits).ToList();
        radio.SwitchTransmit([frequencyId]);
        _givingBack = null;
        _held = frequencyId;
        _earlier = earlier;

        try
        {
            radio.SetKeyed(true);
        }
        catch
        {
            Release(radio);
            throw;
        }
    }

    /// <summary>Lets go: the radio at once, and the TX given back when the transmission is over.</summary>
    public void Release(IRadioSwitchboard radio)
    {
        if (!LetGo(radio))
            return;

        if (!radio.Transmitting)
        {
            GiveBack(radio);
        }
    }

    /// <summary>Call when the radio's keying changes, with whether it was keyed then.</summary>
    public void TransmittingChanged(IRadioSwitchboard radio, bool transmitting)
    {
        if (transmitting || radio.Transmitting || _held is not null)
            return;

        GiveBack(radio);
    }

    /// <summary>When the extension stops: lets go, and gives the TX back at once, even mid-transmission.</summary>
    public void Stop(IRadioSwitchboard radio)
    {
        LetGo(radio);
        GiveBack(radio);
    }

    bool LetGo(IRadioSwitchboard radio)
    {
        if (_held is not { } held)
            return false;

        _held = null;
        _givingBack = (held, _earlier);
        _earlier = [];
        radio.SetKeyed(false);
        return true;
    }

    void GiveBack(IRadioSwitchboard radio)
    {
        if (_givingBack is not { } givingBack)
            return;

        _givingBack = null;
        var (held, earlier) = givingBack;
        var frequencies = radio.Frequencies;
        if (frequencies.Any(id => id != held && radio.Transmits(id)))
            return;

        radio.SwitchTransmit(earlier.Where(frequencies.Contains).ToList());
    }
}
