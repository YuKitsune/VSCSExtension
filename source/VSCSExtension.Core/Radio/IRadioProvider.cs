namespace VSCSExtension.Core.Radio;

/// <summary>
/// A frequency on the VSCS.
/// </summary>
/// <param name="Id">The provider's ID for the frequency. Stable while the frequency is on the VSCS.</param>
/// <param name="Name">The name of the position, e.g. "ML-BIK_CTR".</param>
/// <param name="Frequency">The frequency in Hz.</param>
/// <param name="Receive">The controller hears the frequency.</param>
/// <param name="Transmit">The controller's transmissions go out on the frequency.</param>
/// <param name="Receiving">Somebody is transmitting on the frequency now.</param>
/// <param name="ReceivingCallsigns">The callsigns transmitting on the frequency now.</param>
public sealed record RadioStation(
    string Id,
    string Name,
    uint Frequency,
    bool Receive,
    bool Transmit,
    bool Receiving,
    IReadOnlyList<string> ReceivingCallsigns);

/// <summary>
/// The controller's radio: the frequencies on the VSCS, and whether the controller is transmitting.
/// </summary>
/// <remarks>
/// The events can be raised on any thread. The methods can be called on any thread, so a provider must switch to the
/// thread its system needs.
/// </remarks>
public interface IRadioProvider
{
    /// <summary>The frequencies on the VSCS now.</summary>
    IReadOnlyList<RadioStation> GetStations();

    /// <summary>True while the controller is transmitting (PTT is held).</summary>
    bool Transmitting { get; }

    /// <summary>Raised when a frequency is added, removed, or changes.</summary>
    event EventHandler? StationsChanged;

    /// <summary>Raised when <see cref="Transmitting"/> changes.</summary>
    event EventHandler? TransmittingChanged;

    /// <summary>Turns receiving on or off. Turning it off also turns transmitting off.</summary>
    Task SetReceive(string stationId, bool receive, CancellationToken cancellationToken);

    /// <summary>
    /// Turns transmitting on or off. Turning it on also turns receiving on: a frequency that transmits must receive.
    /// </summary>
    Task SetTransmit(string stationId, bool transmit, CancellationToken cancellationToken);
}
