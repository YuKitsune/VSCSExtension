using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Cuts the controller's own frequency audio into transmissions by the gate (transmitting on a transmit frequency): one
/// each time the gate opens, however quiet or short. A transmission ends when the gate closes or the audio stops, and
/// is cut every 90 s.
/// </summary>
/// <remarks>
/// A transmission is stamped with the frequencies, callsign and position ID it went out with when its audio starts. One
/// with no frequency to transmit on records nothing until the gate closes. Not thread-safe: the capture pipeline runs it on its
/// thread. It takes its times from what it is given.
/// </remarks>
public sealed class GatedSegmenter(Action<RawRecording> finished)
{
    public static readonly int MaxClipSamples = AudioFormat.SampleRate * 90;
    public static readonly TimeSpan StreamTimeout = TimeSpan.FromMilliseconds(400);

    bool _open;
    bool _isIgnoringGate; // the gate is open, but nothing is being transmitted (no transmit frequency)
    PcmBuffer? _clip;
    DateTime _startUtc;
    DateTime _lastAudioUtc;
    IReadOnlyList<uint> _frequenciesHz = [];
    string _callsign = "You";
    string? _positionId;

    /// <summary>The gate opened or closed.</summary>
    public void Gate(bool open)
    {
        _open = open;
        if (open)
        {
            return;
        }

        _isIgnoringGate = false;
        Finish();
    }

    /// <summary>A block of the controller's audio, in stored units, at <paramref name="at"/>.</summary>
    public void Audio(short[] samples, int count, DateTime at, CaptureContext context)
    {
        _lastAudioUtc = at;
        if (!_open)
        {
            return;
        }

        if (_clip is null && (_isIgnoringGate || !Begin(at, context)))
        {
            // The gate is open, but nothing is transmitted: wait for it to close
            _isIgnoringGate = true;
            return;
        }

        _clip!.Add(samples, 0, count);
        if (_clip.Length >= MaxClipSamples)
        {
            Finish();
        }
    }

    /// <summary>Ends the transmission if the audio has stopped. Call regularly.</summary>
    public void Tick(DateTime now)
    {
        if (_clip is not null && now - _lastAudioUtc > StreamTimeout)
        {
            Finish();
        }
    }

    /// <summary>Drops what is being said. The rest of the transmission, if it carries on, is a new recording.</summary>
    public void Discard()
    {
        _clip?.Clear();
        _clip = null;
    }

    bool Begin(DateTime at, CaptureContext context)
    {
        if (context.TransmitFrequencies.Count == 0)
        {
            return false;
        }

        _clip = new PcmBuffer();
        _startUtc = at;
        _frequenciesHz = context.TransmitFrequencies;
        _callsign = string.IsNullOrEmpty(context.Callsign) ? "You" : context.Callsign!;
        _positionId = string.IsNullOrWhiteSpace(context.PositionId) ? null : context.PositionId;
        return true;
    }

    void Finish()
    {
        if (_clip is null)
        {
            return;
        }

        var pcm = _clip;
        _clip = null;
        if (pcm.Length == 0)
        {
            return;
        }

        finished(new RawRecording
        {
            Pcm = pcm,
            StartUtc = _startUtc,
            EndUtc = _startUtc + TimeSpan.FromSeconds(pcm.Length / (double)AudioFormat.SampleRate),
            FrequencyHz = _frequenciesHz[0],
            Callsigns = [_callsign],
            Participants = _frequenciesHz.Select(hz => (Participant)new FrequencyParticipant(_callsign, _positionId, hz)).ToList(),
            IsOwn = true,
        });
    }
}
