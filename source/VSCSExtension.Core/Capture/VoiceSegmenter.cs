using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Pcm;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Cuts one controller's line audio into utterances. vatSys streams an open line all the time, with no push to talk and
/// no gate (mic noise, and a faint copy of the other controller's frequency audio), so speech is found by its level
/// against the controller's own noise. Publishes <see cref="LineSpeechStarted"/>.
/// </summary>
/// <remarks>Not thread-safe: the capture pipeline runs it on its thread. It takes its times from what it is given.</remarks>
public sealed class VoiceSegmenter(string user, bool own, IMessageBus bus, Action<RawRecording> finished)
{
    public const int BlockSamples = 480; // 10 ms analysis block
    public static readonly int PreRollSamples = Ms(300);
    public static readonly int HangoverSamples = Ms(1200);
    public static readonly int OnsetBlocks = 3; // 30 ms of speech before an utterance starts
    public static readonly int MinSpeechSamples = Ms(300);
    public static readonly int MaxClipSamples = AudioFormat.SampleRate * 90;

    /// <summary>
    /// A stream that has had no audio for this long has stopped: vatSys streams an open line all the time, silence
    /// included, so the line has closed.
    /// </summary>
    public static readonly TimeSpan StreamTimeout = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Real-level RMS below which nothing counts as speech, whatever the noise floor. Low, because vatSys sends other
    /// controllers' raw mic on lines (often quiet); the noise-floor test and the loopback check in
    /// <see cref="CallBleed"/> keep line noise and frequency loopback out.
    /// </summary>
    public const float AbsoluteSpeechRms = 0.005f;

    /// <summary>Speech must be this many times the noise floor (about 12 dB).</summary>
    public const float FloorRatio = 4f;

    readonly short[] _preRoll = new short[PreRollSamples];
    int _preRollPos;
    bool _preRollFull;

    readonly short[] _block = new short[BlockSamples];
    int _blockLen;
    double _floor = -1;
    int _speechRun;

    PcmBuffer? _clip;
    int _speechSamples;
    int _sinceSpeech;
    DateTime _clipStartUtc;

    /// <summary>When audio last arrived.</summary>
    public DateTime LastAudioUtc { get; private set; }

    /// <summary>Line audio, in real units, that arrived at <paramref name="at"/>.</summary>
    public void Audio(short[] samples, int count, DateTime at)
    {
        LastAudioUtc = at;
        for (var i = 0; i < count; i++) Push(samples[i], at);
    }

    /// <summary>The stream has stopped: ends the utterance being said, if it was long enough.</summary>
    public void Finish(DateTime at)
    {
        var recording = Close(at);
        Discard();
        if (recording is not null) finished(recording);
    }

    /// <summary>Drops everything in progress.</summary>
    public void Discard()
    {
        _clip?.Clear();
        _clip = null;
        Array.Clear(_preRoll, 0, _preRoll.Length);
        Array.Clear(_block, 0, _block.Length);
    }

    void Push(short v, DateTime at)
    {
        _block[_blockLen++] = v;
        if (_blockLen < BlockSamples) return;
        _blockLen = 0;

        double sum = 0;
        for (var i = 0; i < BlockSamples; i++)
        {
            var x = _block[i] / 32768.0;
            sum += x * x;
        }

        var rms = Math.Sqrt(sum / BlockSamples);

        // The noise floor follows quiet quickly and loud only very slowly, so speech doesn't raise it
        if (_floor < 0) _floor = rms;
        else if (rms < _floor) _floor += (rms - _floor) * 0.2;
        else _floor += (rms - _floor) * 0.002;
        _floor = Math.Max(_floor, 1e-5);

        var speech = rms > AbsoluteSpeechRms && rms > _floor * FloorRatio;
        _speechRun = speech ? _speechRun + 1 : 0;

        if (_clip is null)
        {
            if (_speechRun >= OnsetBlocks)
            {
                Begin(at);
                bus.Publish(new LineSpeechStarted(user));
                // The onset blocks are already in the pre-roll; this block follows them
                _clip!.Add(_block, 0, BlockSamples);
                _speechSamples = OnsetBlocks * BlockSamples;
                _sinceSpeech = 0;
            }
            else
            {
                AddPreRoll(_block);
            }

            return;
        }

        _clip.Add(_block, 0, BlockSamples);
        if (speech)
        {
            _speechSamples += BlockSamples;
            _sinceSpeech = 0;
        }
        else
        {
            _sinceSpeech += BlockSamples;
        }

        if (_sinceSpeech >= HangoverSamples)
        {
            if (Close(at) is { } done) finished(done);
        }
        else if (_clip.Length >= MaxClipSamples)
        {
            // Very long talking: cut, and carry on
            if (Close(at) is { } done) finished(done);
            Begin(at);
            _speechSamples = 0;
        }
    }

    void Begin(DateTime at)
    {
        _clip = new PcmBuffer();
        if (_preRollFull) _clip.Add(_preRoll, _preRollPos, PreRollSamples - _preRollPos);
        _clip.Add(_preRoll, 0, _preRollPos);
        Array.Clear(_preRoll, 0, _preRoll.Length);
        _preRollPos = 0;
        _preRollFull = false;
        _clipStartUtc = at - TimeSpan.FromSeconds(_clip.Length / (double)AudioFormat.SampleRate);
    }

    void AddPreRoll(short[] block)
    {
        for (var i = 0; i < block.Length; i++)
        {
            _preRoll[_preRollPos++] = block[i];
            if (_preRollPos == PreRollSamples)
            {
                _preRollPos = 0;
                _preRollFull = true;
            }
        }
    }

    // Closes the utterance being said. Null if there was none, or it was too short.
    RawRecording? Close(DateTime at)
    {
        if (_clip is null) return null;
        var pcm = _clip;
        var length = pcm.Length;
        _clip = null;

        // Trim most of the trailing hangover, keeping a short tail
        var tail = Math.Min(_sinceSpeech, HangoverSamples) - Ms(250);
        if (tail > 0) length -= Math.Min(tail, length);

        if (_speechSamples < MinSpeechSamples || length <= 0)
        {
            pcm.Clear();
            return null;
        }

        pcm.Truncate(length);

        // Stored in the same headroom-scaled units as transmissions
        for (var i = 0; i < length; i++) pcm[i] = (short)(pcm[i] / AudioFormat.StorageHeadroom);
        return new RawRecording
        {
            Pcm = pcm,
            StartUtc = _clipStartUtc,
            EndUtc = _clipStartUtc + TimeSpan.FromSeconds(length / (double)AudioFormat.SampleRate),
            FrequencyHz = 0,
            Callsigns = [user],
            IsOwn = own,
        };
    }

    static int Ms(int ms) => AudioFormat.SampleRate * ms / 1000;
}
