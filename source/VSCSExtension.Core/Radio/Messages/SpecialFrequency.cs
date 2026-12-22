namespace VSCSExtension.Core.Radio.Messages;

/// <summary>
/// A frequency any VSCS can add, beside the controller's own stations: Guard (121.500, the emergency frequency) and
/// Unicom (122.800). Heard and transmitted on from the same transceiver sites as the controller's own frequencies.
/// </summary>
public enum SpecialFrequency
{
    Guard,
    Unicom
}
