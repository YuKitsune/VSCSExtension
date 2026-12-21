namespace VSCSExtension.Core.Playback.Audio;

/// <summary>A hotline or coldline with a call on it: the other controller, the kind of line, and whether it is open.</summary>
public sealed class LineInfo
{
    public LineInfo(string? callsign, string type, bool isOpen, bool callsignFromAtc = true, string? positionId = null)
    {
        PositionId = positionId;
        CallsignFromAtc = callsignFromAtc;
        Callsign = callsign;
        Type = type;
        IsOpen = isOpen;
    }

    /// <summary>The other controller, e.g. "ML-ELW_CTR", or else the line's key (null if neither is known).</summary>
    public string? Callsign { get; }

    /// <summary>The position ID at the other end (e.g. "SAN"), as the line's key shows it, if it has one.</summary>
    public string? PositionId { get; }

    /// <summary>"Hotline" or "Coldline".</summary>
    public string Type { get; }

    /// <summary>Connected: the voice path is open. Otherwise it is ringing in or out.</summary>
    public bool IsOpen { get; }

    /// <summary>The callsign is the connected controller's; false when it is only the line's key (no controller attached).</summary>
    public bool CallsignFromAtc { get; }
}
