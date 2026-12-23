using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Cuts one receiver's audio into transmissions by AFV's speaker markers (who is transmitting): with 150 ms before,
/// 350 ms after so that a pause doesn't cut it in two, at least 250 ms long, and cut every 90 s. Publishes
/// <see cref="IncomingTransmissionStarted"/> and <see cref="IncomingTransmissionEnded"/>, and while a station is heard
/// over the controller's transmission, <see cref="BlockingStarted"/> and <see cref="BlockingEnded"/>.
/// </summary>
/// <remarks>Not thread-safe: the capture pipeline runs it on its thread. It takes its times from what it is given.</remarks>
public sealed class MarkedSegmenter(IMessageBus bus, Action<RawRecording> finished)
{
    public static readonly int PreRollSamples = Ms(150);
    public static readonly int HangoverSamples = Ms(350);
    public static readonly int MinRxSamples = Ms(250);
    public static readonly int MaxClipSamples = AudioFormat.SampleRate * 90;

    enum State { Idle, Receiving, Hangover }

    readonly short[] _preRoll = new short[PreRollSamples];
    int _preRollPos;
    bool _preRollFull;

    State _state = State.Idle;
    PcmBuffer _buffer = new();
    int _rxSamples;
    int _hangoverLeft;
    DateTime _startUtc;
    uint _frequency;
    readonly List<string> _callsigns = [];
    int _maxSimultaneous;
    bool _blockedWhileTransmitting;
    uint? _blockingOn; // the frequency BlockingStarted was published for, until BlockingEnded

    /// <summary>A transmission is being received, or is in its hangover.</summary>
    public bool Active => _state != State.Idle;

    /// <summary>The frequency of the transmission being received.</summary>
    public uint FrequencyHz => _frequency;

    /// <summary>AFV's speaker markers changed, at <paramref name="at"/>, before the audio they are heard in.</summary>
    public void Speakers(IReadOnlyList<string> current, uint frequencyHz, bool whileTransmitting, DateTime at)
    {
        FollowSpeakers(current, frequencyHz, whileTransmitting, at);
        Block(whileTransmitting && current.Count > 0 ? current[0] : null, frequencyHz);
    }

    void FollowSpeakers(IReadOnlyList<string> current, uint frequencyHz, bool whileTransmitting, DateTime at)
    {
        if (current.Count > 0)
        {
            if (_state == State.Idle)
            {
                Start(frequencyHz, at);
            }

            _state = State.Receiving;
            foreach (var c in current)
            {
                if (!string.IsNullOrWhiteSpace(c) && !_callsigns.Contains(c))
                {
                    _callsigns.Add(c);
                }
            }

            _maxSimultaneous = Math.Max(_maxSimultaneous, current.Count);
            if (whileTransmitting)
            {
                _blockedWhileTransmitting = true;
            }
        }
        else if (_state == State.Receiving)
        {
            _state = State.Hangover;
            _hangoverLeft = HangoverSamples;
        }
    }

    /// <summary>A block of the receiver's audio, in stored units, read at <paramref name="at"/>.</summary>
    public void Audio(short[] samples, int count, DateTime at)
    {
        if (count <= 0)
        {
            return;
        }

        if (_state == State.Idle)
        {
            WritePreRoll(samples, count);
            return;
        }

        _buffer.Add(samples, 0, count);
        if (_state == State.Receiving)
        {
            _rxSamples += count;
        }

        if (_state == State.Hangover)
        {
            _hangoverLeft -= count;
            if (_hangoverLeft <= 0)
            {
                Finish(at, continueAfter: false);
            }
        }
        else if (_buffer.Length >= MaxClipSamples)
        {
            // A stuck mic or a very long transmission: close this one, and carry on in a new one
            Finish(at, continueAfter: true);
        }
    }

    /// <summary>Drops anything in progress, and ends the transmission being received.</summary>
    public void Discard()
    {
        Block(null, _frequency);
        if (_state != State.Idle)
        {
            bus.Publish(new IncomingTransmissionEnded(_frequency));
        }

        _buffer.Clear();
        _rxSamples = 0;
        _callsigns.Clear();
        _blockedWhileTransmitting = false;
        _state = State.Idle;
        ClearPreRoll();
    }

    // The station heard over the controller's transmission, or null when none is: publishes the change, if it is one
    void Block(string? callsign, uint frequencyHz)
    {
        if (callsign is not null && _blockingOn is null)
        {
            _blockingOn = frequencyHz;
            bus.Publish(new BlockingStarted(frequencyHz, callsign));
        }
        else if (callsign is null && _blockingOn is { } on)
        {
            _blockingOn = null;
            bus.Publish(new BlockingEnded(on));
        }
    }

    void Start(uint frequencyHz, DateTime at)
    {
        _frequency = frequencyHz;
        _startUtc = at - TimeSpan.FromSeconds(PreRollLength / (double)AudioFormat.SampleRate);
        _buffer = new PcmBuffer();
        _rxSamples = 0;
        _callsigns.Clear();
        _maxSimultaneous = 0;
        _blockedWhileTransmitting = false;
        CopyPreRollInto();
        bus.Publish(new IncomingTransmissionStarted(frequencyHz));
    }

    void Finish(DateTime at, bool continueAfter)
    {
        var carryCallsigns = continueAfter ? _callsigns.ToList() : null;
        var carryBlocked = continueAfter && _blockedWhileTransmitting;
        if (_rxSamples >= MinRxSamples)
        {
            finished(new RawRecording
            {
                Pcm = _buffer,
                StartUtc = _startUtc,
                EndUtc = at,
                FrequencyHz = _frequency,
                Callsigns = _callsigns.ToList(),
                Blocked = _maxSimultaneous > 1,
                BlockedWhileTransmitting = _blockedWhileTransmitting,
            });
        }
        else
        {
            _buffer.Clear();
        }

        _buffer = new PcmBuffer();
        _state = State.Idle;
        ClearPreRoll();

        if (continueAfter)
        {
            Start(_frequency, at);
            _state = State.Receiving;
            _callsigns.AddRange(carryCallsigns!);
            _maxSimultaneous = 1;
            _blockedWhileTransmitting = carryBlocked;
        }
        else
        {
            bus.Publish(new IncomingTransmissionEnded(_frequency));
        }
    }

    int PreRollLength => _preRollFull ? _preRoll.Length : _preRollPos;

    void WritePreRoll(short[] samples, int count)
    {
        for (var i = 0; i < count; i++)
        {
            _preRoll[_preRollPos++] = samples[i];
            if (_preRollPos == _preRoll.Length)
            {
                _preRollPos = 0;
                _preRollFull = true;
            }
        }
    }

    void CopyPreRollInto()
    {
        if (_preRollFull)
        {
            _buffer.Add(_preRoll, _preRollPos, _preRoll.Length - _preRollPos);
            _buffer.Add(_preRoll, 0, _preRollPos);
        }
        else
        {
            _buffer.Add(_preRoll, 0, _preRollPos);
        }
    }

    void ClearPreRoll()
    {
        Array.Clear(_preRoll, 0, _preRoll.Length);
        _preRollPos = 0;
        _preRollFull = false;
    }

    static int Ms(int ms) => AudioFormat.SampleRate * ms / 1000;
}
