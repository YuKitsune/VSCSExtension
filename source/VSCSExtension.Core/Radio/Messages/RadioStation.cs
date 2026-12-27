namespace VSCSExtension.Core.Radio.Messages;

/// <summary>
/// A frequency on the VSCS.
/// </summary>
/// <param name="Id">The provider's ID for the frequency. Stable while the frequency is on the VSCS.</param>
/// <param name="Name">Its name: the position ID (e.g. "BIK"), or else the frequency's own name.</param>
/// <param name="Frequency">The frequency in Hz.</param>
/// <param name="Receive">The controller hears the frequency.</param>
/// <param name="Transmit">The controller's transmissions go out on the frequency.</param>
/// <param name="Receiving">Somebody is transmitting on the frequency now.</param>
/// <param name="ReceivingCallsigns">The callsigns transmitting on the frequency now.</param>
/// <param name="IsCrossCoupled">
/// The frequency transmits and is cross-coupled: joined to the others that transmit, so what is said on one goes out on
/// all of them, pilots included. Cross-coupling is on or off for every frequency at once.
/// </param>
public sealed record RadioStation(
    string Id,
    string Name,
    uint Frequency,
    bool Receive,
    bool Transmit,
    bool Receiving,
    IReadOnlyList<string> ReceivingCallsigns,
    bool IsCrossCoupled = false);
