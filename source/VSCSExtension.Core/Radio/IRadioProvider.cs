using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.Core.Radio;

/// <summary>A station that can be added to the VSCS, as offered to the controller.</summary>
/// <param name="Callsign">The station's name, which is what is added, e.g. "SY-N_APP".</param>
/// <param name="PositionId">The position ID of the station (e.g. "SAN"), if it has one.</param>
/// <param name="Frequency">The station's frequency in Hz, if it is known.</param>
/// <param name="Source">Where the station comes from.</param>
public sealed record StationOption(
    string Callsign,
    string? PositionId,
    uint? Frequency = null,
    StationSource Source = StationSource.OwnPosition);

/// <summary>Where a station offered for adding comes from.</summary>
public enum StationSource
{
    /// <summary>The controller's own position: its sectors, its controller info, and its callsign.</summary>
    OwnPosition,

    /// <summary>The profile: another sector in its Sectors.xml.</summary>
    Profile,

    /// <summary>Guard and Unicom (<see cref="SpecialFrequency"/>), added by their names.</summary>
    Other
}

/// <summary>
/// The controller's radio: the frequencies on the VSCS, and whether the controller is transmitting.
/// </summary>
/// <remarks>
/// <para>
/// A provider publishes <see cref="RadioStationsChanged"/>, <see cref="OwnTransmissionStarted"/> and
/// <see cref="OwnTransmissionEnded"/>. The methods can be called on any thread, so a provider must switch to the
/// thread its system needs.
/// </para>
/// <para>
/// Guard and Unicom (<see cref="SpecialFrequency"/>) are offered for adding (<see cref="StationSource.Other"/>), and are
/// added by their names. Added, they have their fixed IDs (<see cref="SpecialFrequencies.Id"/>), need the transceiver
/// sites of at least one of the controller's own frequencies, and go with the last of them. Otherwise they are
/// frequencies like the others.
/// </para>
/// </remarks>
public interface IRadioProvider
{
    /// <summary>The frequencies on the VSCS now, in its order.</summary>
    IReadOnlyList<RadioStation> GetStations();

    /// <summary>True while the controller is transmitting (PTT is held).</summary>
    bool Transmitting { get; }

    /// <summary>Turns receiving on or off. Turning it off also turns transmitting off.</summary>
    Task SetReceive(string stationId, bool receive, CancellationToken cancellationToken);

    /// <summary>
    /// Turns transmitting on or off. Turning it on also turns receiving on: a frequency that transmits must receive.
    /// </summary>
    Task SetTransmit(string stationId, bool transmit, CancellationToken cancellationToken);

    /// <summary>The stations to offer the controller when adding a frequency, such as those of their position.</summary>
    Task<IReadOnlyList<StationOption>> GetStationOptions(CancellationToken cancellationToken);

    /// <summary>
    /// Adds a station's frequencies to the VSCS. They arrive later, through <see cref="RadioStationsChanged"/>.
    /// </summary>
    /// <param name="stationName">The station's name (a callsign, e.g. "SY-N_APP"), or GUARD or UNICOM.</param>
    /// <param name="group">Add every frequency of the station's group, not only the station's own.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task AddStation(string stationName, bool group, CancellationToken cancellationToken);

    /// <summary>
    /// Presses or releases push to talk, as the controller's PTT key does: while pressed, the controller transmits on the
    /// frequencies with TX on. Releasing only ends a transmission that this started, never one from the PTT key.
    /// </summary>
    Task SetPushToTalk(bool pressed, CancellationToken cancellationToken);

    /// <summary>
    /// Transmits on one frequency alone until <see cref="ReleaseTransmit"/>: its TX on, TX off on every other, and the
    /// radio keyed. See <see cref="Radio.HoldTransmit"/> for the rules.
    /// </summary>
    /// <exception cref="InvalidOperationException">Another is held, or the controller cannot transmit or is
    /// transmitting already. Nothing changed.</exception>
    Task HoldTransmit(string stationId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends <see cref="HoldTransmit"/>: lets go of the radio, and gives back the TX the controller had when the
    /// transmission is over. Nothing happens if none is held.
    /// </summary>
    Task ReleaseTransmit(CancellationToken cancellationToken);

    /// <summary>Removes a frequency from the VSCS. It goes, through <see cref="RadioStationsChanged"/>.</summary>
    Task RemoveStation(string stationId, CancellationToken cancellationToken);
}
