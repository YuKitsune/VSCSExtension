using VSCSExtension.Core.Pcm;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Turns the receivers' and the controller's transmissions into the ones kept. A frequency with several transceivers hears
/// one transmission on more than one receiver: those copies are collapsed into the loudest, before anything is encoded.
/// Silence is dropped, but never the controller's own transmission. Keeps the transmissions kept recently, for
/// <see cref="CallBleed"/>.
/// </summary>
/// <remarks>Not thread-safe: the capture pipeline runs it on its thread. It takes its times from what it is given.</remarks>
public sealed class TransmissionAssembler(Action<RawRecording> kept)
{
    /// <summary>In stored (headroom-scaled) units: roughly 0.004 of real level.</summary>
    public const double SilenceRms = 0.0005;

    /// <summary>
    /// The longest a transmission waits for its copies, from when it ends. It waits while any receiver on its frequency is
    /// still receiving, but no longer than this.
    /// </summary>
    public static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(2);

    /// <summary>How long a transmission is kept for <see cref="CallBleed"/>: longer than a line call can last.</summary>
    public static readonly TimeSpan RecentFor = TimeSpan.FromMinutes(10);

    readonly List<(RawRecording Recording, double Rms)> _waiting = [];
    readonly List<RecentTransmission> _recent = [];

    /// <summary>The transmissions kept recently, oldest first.</summary>
    public IReadOnlyList<RecentTransmission> Recent => _recent;

    /// <summary>Whether a transmission is waiting for its copies.</summary>
    public bool Waiting => _waiting.Count > 0;

    /// <summary>A transmission from a receiver, or the controller's own.</summary>
    public void Add(RawRecording recording)
    {
        var rms = Rms(recording.Pcm);
        if (recording.IsOwn)
        {
            // Push to talk held on a transmit frequency is a transmission, however quiet. Nobody else hears it to copy it.
            Keep(recording, rms);
            return;
        }

        if (rms < SilenceRms)
        {
            recording.Pcm.Clear();
            return;
        }

        _waiting.Add((recording, rms));
    }

    /// <summary>
    /// Keeps the transmissions done waiting for their copies: those whose frequency no receiver is
    /// <paramref name="receiving"/> on, and those that ended <see cref="HoldLimit"/> before <paramref name="now"/>.
    /// </summary>
    public void Release(Func<uint, bool> receiving, DateTime now)
    {
        if (_waiting.Count == 0) return;
        var done = _waiting
            .Where(w => !receiving(w.Recording.FrequencyHz) || now - w.Recording.EndUtc >= HoldLimit)
            .ToList();
        if (done.Count == 0) return;
        foreach (var w in done) _waiting.Remove(w);

        // The loudest copy first: each one after that a kept one copies is dropped
        foreach (var (recording, rms) in done.OrderByDescending(w => w.Rms))
        {
            if (_recent.Any(r => IsCopy(r, recording)) || _waiting.Any(w => w.Rms > rms && IsCopy(w.Recording, recording)))
            {
                recording.Pcm.Clear();
                continue;
            }

            Keep(recording, rms);
        }
    }

    /// <summary>Forgets transmissions that ended <see cref="RecentFor"/> before <paramref name="now"/>.</summary>
    public void Prune(DateTime now) => _recent.RemoveAll(r => now - r.EndUtc > RecentFor);

    /// <summary>Drops every transmission waiting, and forgets those kept.</summary>
    public void Wipe()
    {
        foreach (var (recording, _) in _waiting) recording.Pcm.Clear();
        _waiting.Clear();
        _recent.Clear();
    }

    void Keep(RawRecording recording, double rms)
    {
        _recent.Add(new RecentTransmission(recording.FrequencyHz, recording.StartUtc, recording.EndUtc,
            recording.Callsigns.ToList(), AudioLevel.Speech(recording.Pcm), rms, recording.IsOwn));
        kept(recording);
    }

    // Another receiver's copy of the same transmission: the same frequency, at the same time, from the same station
    static bool IsCopy(RecentTransmission existing, RawRecording recording) =>
        !existing.IsOwn && existing.FrequencyHz == recording.FrequencyHz && Overlaps(existing.StartUtc, existing.EndUtc, recording)
        && existing.Callsigns.Intersect(recording.Callsigns).Any();

    static bool IsCopy(RawRecording other, RawRecording recording) =>
        other.FrequencyHz == recording.FrequencyHz && Overlaps(other.StartUtc, other.EndUtc, recording)
        && other.Callsigns.Intersect(recording.Callsigns).Any();

    static bool Overlaps(DateTime start, DateTime end, RawRecording recording) =>
        start < recording.EndUtc && recording.StartUtc < end;

    static double Rms(PcmBuffer pcm)
    {
        var length = pcm.Length;
        if (length == 0) return 0;
        double sum = 0;
        for (var i = 0; i < length; i++)
        {
            var s = pcm[i] / 32768.0;
            sum += s * s;
        }

        return Math.Sqrt(sum / length);
    }
}
