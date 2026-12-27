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

    /// <summary>The profile: a sector in its Sectors.xml, the own position's included.</summary>
    Profile,

    /// <summary>The extension's settings: an additional frequency, which is no station on the network.</summary>
    Additional
}

/// <summary>
/// The controller's radio: the frequencies on the VSCS, and whether the controller is transmitting.
/// </summary>
/// <remarks>
/// A provider publishes <see cref="RadioStationsChanged"/>, <see cref="CrossCouplingChanged"/>,
/// <see cref="OwnTransmissionStarted"/> and <see cref="OwnTransmissionEnded"/>. The methods can be called on any thread, so a provider must switch to the
/// thread its system needs.
/// </remarks>
public interface IRadioProvider
{
    /// <summary>The frequencies on the VSCS now, in its order.</summary>
    IReadOnlyList<RadioStation> GetStations();

    /// <summary>True while the controller is transmitting.</summary>
    bool Transmitting { get; }

    /// <summary>True while cross-coupling is on, for every frequency.</summary>
    bool IsCrossCouplingOn { get; }

    /// <summary>Turns receiving on or off. Turning it off also turns transmitting off.</summary>
    Task SetReceive(string stationId, bool receive, CancellationToken cancellationToken);

    /// <summary>
    /// Turns transmitting on or off. Turning it on also turns receiving on: a frequency that transmits must receive.
    /// </summary>
    Task SetTransmit(string stationId, bool transmit, CancellationToken cancellationToken);

    /// <summary>
    /// Turns cross-coupling on, for every frequency: those that transmit are joined, so what is said on one goes out on
    /// all of them. It is published as <see cref="CrossCouplingChanged"/>, and shows in
    /// <see cref="RadioStation.IsCrossCoupled"/>, through <see cref="RadioStationsChanged"/>.
    /// </summary>
    Task CoupleFrequencies(CancellationToken cancellationToken);

    /// <summary>
    /// Turns cross-coupling off, for every frequency. It is published as <see cref="CrossCouplingChanged"/>, and shows
    /// in <see cref="RadioStation.IsCrossCoupled"/>, through <see cref="RadioStationsChanged"/>.
    /// </summary>
    Task UncoupleFrequencies(CancellationToken cancellationToken);

    /// <summary>The stations to offer the controller when adding a frequency, such as those of their position.</summary>
    Task<IReadOnlyList<StationOption>> GetStationOptions(CancellationToken cancellationToken);

    /// <summary>
    /// Adds a station's frequencies to the VSCS. They arrive later, through <see cref="RadioStationsChanged"/>.
    /// </summary>
    /// <param name="stationName">The station's name (a callsign, e.g. "SY-N_APP"), or an additional frequency's name.</param>
    /// <param name="group">Add every frequency of the station's group, not only the station's own.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task AddStation(string stationName, bool group, CancellationToken cancellationToken);

    /// <summary>
    /// Begins transmitting: on the frequencies with TX on, or, given <paramref name="stationId"/>, on that frequency
    /// alone: TX moves there for the transmission, and the TX the controller had comes back when it is over. Nothing
    /// happens if the controller is transmitting already (begun in vatSys), but on one frequency alone that is refused.
    /// </summary>
    Task BeginTransmitting(string? stationId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the transmission <see cref="BeginTransmitting"/> began, never one begun in vatSys. Nothing happens if there
    /// is none.
    /// </summary>
    Task EndTransmitting(CancellationToken cancellationToken);

    /// <summary>Removes a frequency from the VSCS. It goes, through <see cref="RadioStationsChanged"/>.</summary>
    Task RemoveStation(string stationId, CancellationToken cancellationToken);
}
