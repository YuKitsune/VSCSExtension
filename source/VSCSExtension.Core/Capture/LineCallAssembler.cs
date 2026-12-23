using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Joins a line call's utterances (the other controller's and the controller's own) into one recording, mixed on one
/// timeline, so that a replay plays both sides as the controller heard them.
/// </summary>
/// <remarks>
/// <para>A call lasts as long as its line is open, pauses included (kept as silence at their real length), and ends a few
/// seconds after the line closes. "Open" comes from vatSys's line state (a hotline or coldline connected), backed up by
/// line audio still arriving. Without either, it ends after a few seconds with nobody talking. Very long calls are cut.
/// A call is named after the kind of line, and lists who it was with even if they never spoke. A line open with nobody
/// talking is a silent call.</para>
/// <para>Each utterance is checked for frequency bleed (<see cref="CallBleed"/>) before it is mixed in.</para>
/// <para>Not thread-safe: the capture pipeline runs it on its thread. It takes its times from what it is given.</para>
/// </remarks>
public sealed class LineCallAssembler(Func<IReadOnlyList<RecentTransmission>> transmissions, Action<RawRecording> finished)
{
    /// <summary>How long after the line closes (or, with no line information, after the last word) a call ends.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan MaxLength = TimeSpan.FromMinutes(5);

    /// <summary>The speech level each side is brought up to (real RMS), and the most it is boosted.</summary>
    public const double TargetSpeechLevel = 0.1;
    public const double MaxBoost = 8;

    DateTime _lastOpenUtc = DateTime.MinValue;

    // The lines open during the call (or just before it): who it was with, and what kind
    readonly List<CallLine> _callLines = [];
    DateTime _callOpenedUtc;
    bool _callHadSpeech; // part of this call was already kept (a long call cut while open)
    readonly List<RawRecording> _parts = [];

    /// <summary>An utterance, finished at <paramref name="now"/>.</summary>
    public void Add(RawRecording utterance, DateTime now)
    {
        if (_parts.Count > 0)
        {
            var start = _parts.Min(p => p.StartUtc);
            // The line closing ends a call in Tick, so a gap only cuts it when the line closed in between
            if (utterance.StartUtc - LastActivity() > Gap || utterance.EndUtc - start > MaxLength)
            {
                Flush(now);
            }
        }

        _parts.Add(utterance);
    }

    /// <summary>
    /// Ends the call once the line has been closed (or silent, without line information) for <see cref="Gap"/>. Call
    /// regularly.
    /// </summary>
    /// <param name="lines">The hotlines and coldlines with a call on them now.</param>
    /// <param name="lineAudio">Line audio is arriving now, which keeps the call going without line information.</param>
    /// <param name="now">The time.</param>
    public void Tick(IReadOnlyList<CallLine> lines, bool lineAudio, DateTime now)
    {
        var open = lines.Where(l => l.IsOpen).ToList();
        if (open.Count > 0 && _callLines.Count == 0)
        {
            _callOpenedUtc = now;
        }

        foreach (var line in open)
        {
            if (!_callLines.Contains(line))
            {
                _callLines.Add(line);
            }
        }

        if (open.Count > 0 || lineAudio)
        {
            _lastOpenUtc = now;
        }

        if (_parts.Count > 0 && now - LastActivity() > Gap)
        {
            Flush(now);
        }
        else if (_parts.Count == 0 && _callLines.Count > 0 && now - _lastOpenUtc > Gap)
        {
            // A line that opened and closed with nobody talking
            if (!_callHadSpeech)
            {
                finished(SilentCall(_callLines.ToList()));
            }

            _callLines.Clear();
            _callHadSpeech = false;
        }
    }

    /// <summary>Drops the call in progress.</summary>
    public void Reset()
    {
        foreach (var part in _parts)
        {
            part.Pcm.Clear();
        }

        _parts.Clear();
        _callLines.Clear();
        _callHadSpeech = false;
    }

    // The later of the last word and the last moment the line was seen open
    DateTime LastActivity()
    {
        var end = _parts.Max(p => p.EndUtc);
        return _lastOpenUtc > end ? _lastOpenUtc : end;
    }

    void Flush(DateTime now)
    {
        // The bleed check, now that any transmission an utterance copies has been captured
        var recent = transmissions();
        var kept = new List<RawRecording>();
        foreach (var part in _parts)
        {
            if (CallBleed.IsCopy(part, AudioLevel.Speech(part.Pcm), recent))
            {
                part.Pcm.Clear();
            }
            else
            {
                kept.Add(part);
            }
        }

        _parts.Clear();
        var withLines = _callLines.ToList();
        // Lines still open carry on into the next part of a cut call; closed ones are done with
        if (now - _lastOpenUtc > TimeSpan.FromSeconds(1))
        {
            _callLines.Clear();
            _callHadSpeech = false;
        }
        else
        {
            _callOpenedUtc = now;
            _callHadSpeech |= kept.Count > 0;
        }

        // Everything said was frequency bleed: still a line call, just a silent one
        if (kept.Count == 0)
        {
            if (withLines.Count > 0)
            {
                finished(SilentCall(withLines));
            }

            return;
        }

        finished(Mix(kept, withLines));
    }

    /// <summary>The utterances mixed on one timeline, each brought up to <see cref="TargetSpeechLevel"/>.</summary>
    static RawRecording Mix(List<RawRecording> utterances, List<CallLine> withLines)
    {
        var start = utterances.Min(p => p.StartUtc);
        var end = utterances.Max(p => p.EndUtc);
        var length = (int)Math.Ceiling((end - start).TotalSeconds * AudioFormat.SampleRate);
        // Mixed straight into 16-bit (saturating), in chunks, so that a long call with long pauses stays small
        var pcm = new PcmBuffer();
        pcm.AddSilence(length);
        foreach (var utterance in utterances)
        {
            var at = (int)Math.Round((utterance.StartUtc - start).TotalSeconds * AudioFormat.SampleRate);
            var n = Math.Min(utterance.Pcm.Length, length - at);
            var gain = BoostFor(utterance);
            for (var i = 0; i < n; i++)
            {
                var v = pcm[at + i] + (int)(utterance.Pcm[i] * gain);
                pcm[at + i] = (short)(v > short.MaxValue ? short.MaxValue : v < short.MinValue ? short.MinValue : v);
            }
        }

        var speakers = utterances.Where(p => !p.IsOwn).Select(p => p.Callsigns.FirstOrDefault()).OfType<string>().Distinct().ToList();
        var names = WhoWith(withLines, speakers);
        foreach (var utterance in utterances)
        {
            utterance.Pcm.Clear();
        }

        return new RawRecording
        {
            Pcm = pcm,
            StartUtc = start,
            EndUtc = end,
            FrequencyHz = 0,
            Participants = names,
            IsOwn = speakers.Count == 0, // only the controller spoke: playing the latest line call skips it
            Line = withLines.Select(l => l.Type).FirstOrDefault(),
        };
    }

    /// <summary>
    /// Who a line call was with: the lines vatSys had on the call, even if nobody on them spoke, or else the callsigns
    /// heard when vatSys had no line on it.
    /// </summary>
    static List<Participant> WhoWith(List<CallLine> withLines, List<string> speakers)
    {
        var names = withLines.Count > 0 ? withLines.Select(l => l.Name) : speakers;
        return names
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => (Participant)new CallParticipant(n))
            .ToList();
    }

    /// <summary>A line call nobody spoke on: who, which line, and when it was open. No audio.</summary>
    RawRecording SilentCall(List<CallLine> withLines)
    {
        var end = _lastOpenUtc;
        var start = _callOpenedUtc == default || _callOpenedUtc > end ? end : _callOpenedUtc;
        return new RawRecording
        {
            StartUtc = start,
            EndUtc = end,
            FrequencyHz = 0,
            Participants = WhoWith(withLines, []),
            Line = withLines.Select(l => l.Type).FirstOrDefault(),
            IsSilent = true,
        };
    }

    /// <summary>
    /// The gain that brings an utterance's speech (its louder half, so that pauses don't count) up to
    /// <see cref="TargetSpeechLevel"/>. It only ever boosts, at most <see cref="MaxBoost"/>.
    /// </summary>
    static double BoostFor(RawRecording utterance)
    {
        var speech = AudioLevel.Speech(utterance.Pcm);
        if (speech <= 1e-6)
        {
            return 1;
        }

        return Math.Max(1, Math.Min(MaxBoost, TargetSpeechLevel / speech));
    }
}
