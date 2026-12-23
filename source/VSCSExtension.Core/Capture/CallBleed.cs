namespace VSCSExtension.Core.Capture;

/// <summary>A transmission captured recently: what a line call's utterances are checked against for bleed.</summary>
/// <param name="FrequencyHz">Its frequency (the first, for the controller's own).</param>
/// <param name="StartUtc">When it started.</param>
/// <param name="EndUtc">When it ended.</param>
/// <param name="Callsigns">Who transmitted.</param>
/// <param name="SpeechLevel">How loud its speech was (real RMS).</param>
/// <param name="Rms">How loud it was overall, in stored units: of two copies, the louder is kept.</param>
/// <param name="IsOwn">The controller's own.</param>
public sealed record RecentTransmission(
    uint FrequencyHz,
    DateTime StartUtc,
    DateTime EndUtc,
    IReadOnlyList<string> Callsigns,
    double SpeechLevel,
    double Rms,
    bool IsOwn);

/// <summary>
/// Keeps frequency and line calls apart. vatSys lines are open mics, so the same speech can reach the controller both
/// ways:
/// <list type="bullet">
/// <item>a controller with a line open to the controller transmits: their transmission arrives on frequency and on the
/// line (and the same for the controller, transmitting with a line open);</item>
/// <item>vatSys mixes each controller's frequency audio into what they send on a line (at 1.4%), so transmissions can
/// turn up faintly in a line's audio.</item>
/// </list>
/// The transmission is the real one; the line's copy is dropped.
/// </summary>
public static class CallBleed
{
    /// <summary>A line utterance by the same speaker overlapping a transmission by this much is a copy.</summary>
    public const double SameSpeakerOverlap = 0.5;

    /// <summary>
    /// Loopback: vatSys mixes a controller's frequency audio into their line at 1.4% (about -37 dB). Line audio that mostly
    /// coincides with frequency traffic and is below this fraction of that traffic's speech level (about -26 dB, a 3-4x
    /// margin over the loopback) is that copy. Real line speech, even a quiet raw mic on a busy frequency, is well above
    /// it.
    /// </summary>
    public const double LoopbackRatio = 0.05;
    public const double LoopbackOverlap = 0.6;

    /// <summary>The loopback threshold (real speech RMS) when the frequency traffic's level isn't known.</summary>
    public const double LoopbackFloor = 0.004;

    /// <param name="utterance">A line utterance.</param>
    /// <param name="speechLevel">Its speech level (<see cref="Pcm.AudioLevel.Speech"/>).</param>
    /// <param name="transmissions">The transmissions captured recently.</param>
    public static bool IsCopy(RawRecording utterance, double speechLevel, IReadOnlyList<RecentTransmission> transmissions)
    {
        var speaker = utterance.Callsigns.FirstOrDefault();
        var total = (utterance.EndUtc - utterance.StartUtc).TotalSeconds;
        if (total <= 0)
        {
            return false;
        }

        double anyOverlap = 0, loudest = 0;
        foreach (var transmission in transmissions)
        {
            var overlap = Overlap(utterance.StartUtc, utterance.EndUtc, transmission.StartUtc, transmission.EndUtc);
            if (overlap <= 0)
            {
                continue;
            }

            if (speaker is not null
                && transmission.Callsigns.Any(c => string.Equals(c, speaker, StringComparison.OrdinalIgnoreCase))
                && overlap / total >= SameSpeakerOverlap)
            {
                return true;
            }

            anyOverlap += overlap;
            loudest = Math.Max(loudest, transmission.SpeechLevel);
        }

        var threshold = loudest > 0 ? loudest * LoopbackRatio : LoopbackFloor;
        return speechLevel < threshold && Math.Min(anyOverlap, total) / total >= LoopbackOverlap;
    }

    static double Overlap(DateTime a0, DateTime a1, DateTime b0, DateTime b1)
    {
        var start = a0 > b0 ? a0 : b0;
        var end = a1 < b1 ? a1 : b1;
        return end > start ? (end - start).TotalSeconds : 0;
    }
}
