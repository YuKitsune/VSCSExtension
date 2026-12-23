using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// A recording before it is encoded: an utterance from a segmenter, or a transmission or line call from an assembler.
/// </summary>
public sealed class RawRecording
{
    /// <summary>The audio, in stored (headroom-scaled) units.</summary>
    public PcmBuffer Pcm = new();
    public DateTime StartUtc;
    public DateTime EndUtc;
    public uint FrequencyHz;
    /// <summary>Who was heard: the callsigns transmitting, or on a line, the speaker.</summary>
    public List<string> Callsigns = [];

    /// <summary>Who the call is listed with. When null, the <see cref="Callsigns"/> on <see cref="FrequencyHz"/>.</summary>
    /// <remarks>A line call's recording always sets it.</remarks>
    public List<Participant>? Participants;

    public bool Blocked;

    /// <summary>Some of it came in while you were transmitting (you blocked each other).</summary>
    public bool BlockedWhileTransmitting;

    /// <summary>Your own voice (your transmission, or your side of a line).</summary>
    public bool IsOwn;

    /// <summary>For a line call: "Hotline" or "Coldline", if known.</summary>
    public string? Line;

    /// <summary>A line call where nobody spoke: logged (who, when, how long) with no audio.</summary>
    public bool IsSilent;
}
