using VSCSExtension.Core.Playback.Messages;
using System;
using System.Collections.Generic;
using System.Linq;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Playback.Audio;

/// <summary>A finished recording handed from the audio thread to the finalizer.</summary>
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

    /// <summary>Your own voice (PTT on frequency, or your side of a line).</summary>
    public bool IsOwn;

    /// <summary>For a line call: "Hotline" or "Coldline", if known.</summary>
    public string? Line;

    /// <summary>A line call where nobody spoke: logged (who, when, how long) with no audio.</summary>
    public bool IsSilent;
}

/// <summary>
/// Cuts one receiver's audio into transmissions using AFV's own "who is transmitting" events.
/// Everything except <see cref="RequestReset"/> runs on the audio thread, so it does no locking.
/// </summary>
public sealed class ClipRecorder
{
    public static readonly int PreRollSamples = Ms(150);
    public static readonly int HangoverSamples = Ms(350);
    public static readonly int MinRxSamples = Ms(250);
    public static readonly int MaxClipSamples = AudioFormat.SampleRate * 90;

    private enum State { Idle, Receiving, Hangover }

    private readonly IRecordingSink sink;
    private readonly IMessageBus bus;
    private readonly TimeProvider time;

    private readonly short[] preRoll = new short[PreRollSamples];
    private int preRollPos;
    private bool preRollFull;

    private State state = State.Idle;
    private PcmBuffer buffer = new();
    private int rxSamples;
    private int hangoverLeft;
    private DateTime startUtc;
    private uint frequency;
    private readonly List<string> callsigns = new List<string>();
    private int maxSimultaneous;
    private bool blockedWhileTransmitting;
    private volatile bool resetRequested;

    /// <param name="sink">Where each transmission goes.</param>
    /// <param name="bus">Where <see cref="IncomingTransmissionStarted"/> and <see cref="IncomingTransmissionEnded"/> are published.</param>
    /// <param name="time">The time.</param>
    public ClipRecorder(IRecordingSink sink, IMessageBus bus, TimeProvider time)
    {
        this.sink = sink;
        this.bus = bus;
        this.time = time;
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    public bool IsRecording => state != State.Idle;

    /// <summary>Called from AFV's receiver, on the audio thread, just before that block of audio is read.</summary>
    public void OnCallsignsChanged(IList<string> current, uint frequencyHz)
    {
        if (current != null && current.Count > 0)
        {
            if (state == State.Idle)
            {
                Start(frequencyHz);
            }
            state = State.Receiving;
            foreach (var c in current)
            {
                if (!string.IsNullOrWhiteSpace(c) && !callsigns.Contains(c)) callsigns.Add(c);
            }
            maxSimultaneous = Math.Max(maxSimultaneous, current.Count);
        }
        else if (state == State.Receiving)
        {
            state = State.Hangover;
            hangoverLeft = HangoverSamples;
        }
    }

    /// <summary>The transmission being recorded (partly) blocked your own. Audio thread.</summary>
    public void MarkBlockedWhileTransmitting()
    {
        if (state != State.Idle) blockedWhileTransmitting = true;
    }

    /// <summary>Called with every block the receiver produces (on the audio thread).</summary>
    public void Process(float[] samples, int offset, int count)
    {
        if (resetRequested)
        {
            resetRequested = false;
            DiscardAll();
        }
        if (count <= 0) return;

        if (state == State.Idle)
        {
            WritePreRoll(samples, offset, count);
            return;
        }

        Append(samples, offset, count);
        if (state == State.Receiving) rxSamples += count;

        if (state == State.Hangover)
        {
            hangoverLeft -= count;
            if (hangoverLeft <= 0) Finish(continueAfter: false);
        }
        else if (buffer.Length >= MaxClipSamples)
        {
            // Stuck mic or a very long transmission: close this clip and keep going in a new one.
            Finish(continueAfter: true);
        }
    }

    /// <summary>Thread-safe: drops anything in progress on the next audio block.</summary>
    public void RequestReset() => resetRequested = true;

    /// <summary>
    /// The receiver has gone, so no more audio comes: drops anything in progress, and ends the transmission being received
    /// now. Thread-safe.
    /// </summary>
    public void Abandon()
    {
        resetRequested = true;
        if (state != State.Idle) bus.Publish(new IncomingTransmissionEnded(frequency));
    }

    private void Start(uint frequencyHz)
    {
        frequency = frequencyHz;
        startUtc = Now() - TimeSpan.FromSeconds(PreRollLength / (double)AudioFormat.SampleRate);
        buffer = new PcmBuffer();
        rxSamples = 0;
        callsigns.Clear();
        maxSimultaneous = 0;
        blockedWhileTransmitting = false;
        CopyPreRollInto();
        bus.Publish(new IncomingTransmissionStarted(frequencyHz));
    }

    private void Finish(bool continueAfter)
    {
        var carryCallsigns = continueAfter ? callsigns.ToList() : null;
        bool carryBlocked = continueAfter && blockedWhileTransmitting;
        if (rxSamples >= MinRxSamples)
        {
            sink.Add(new RawRecording
            {
                Pcm = buffer,
                StartUtc = startUtc,
                EndUtc = Now(),
                FrequencyHz = frequency,
                Callsigns = callsigns.ToList(),
                Blocked = maxSimultaneous > 1,
                BlockedWhileTransmitting = blockedWhileTransmitting,
            });
        }
        else
        {
            buffer.Clear();
        }
        buffer = new PcmBuffer();
        state = State.Idle;
        ClearPreRoll();

        if (continueAfter)
        {
            Start(frequency);
            state = State.Receiving;
            callsigns.AddRange(carryCallsigns!);
            maxSimultaneous = 1;
            blockedWhileTransmitting = carryBlocked;
        }
        else
        {
            bus.Publish(new IncomingTransmissionEnded(frequency));
        }
    }

    private void DiscardAll()
    {
        if (state != State.Idle) bus.Publish(new IncomingTransmissionEnded(frequency));
        buffer.Clear();
        rxSamples = 0;
        callsigns.Clear();
        blockedWhileTransmitting = false;
        state = State.Idle;
        ClearPreRoll();
    }

    private void Append(float[] samples, int offset, int count)
    {
        for (int i = 0; i < count; i++) buffer.Add(ToShort(samples[offset + i]));
    }

    private int PreRollLength => preRollFull ? preRoll.Length : preRollPos;

    private void WritePreRoll(float[] samples, int offset, int count)
    {
        for (int i = 0; i < count; i++)
        {
            preRoll[preRollPos++] = ToShort(samples[offset + i]);
            if (preRollPos == preRoll.Length) { preRollPos = 0; preRollFull = true; }
        }
    }

    private void CopyPreRollInto()
    {
        if (preRollFull)
        {
            buffer.Add(preRoll, preRollPos, preRoll.Length - preRollPos);
            buffer.Add(preRoll, 0, preRollPos);
        }
        else
        {
            buffer.Add(preRoll, 0, preRollPos);
        }
    }

    private void ClearPreRoll()
    {
        Array.Clear(preRoll, 0, preRoll.Length);
        preRollPos = 0;
        preRollFull = false;
    }

    private static short ToShort(float f)
    {
        // AFV's mix runs well above +/-1.0 before the output volume stage, so store with headroom.
        f /= AudioFormat.StorageHeadroom;
        if (f > 1f) f = 1f; else if (f < -1f) f = -1f;
        return (short)(f * short.MaxValue);
    }

    private static int Ms(int ms) => AudioFormat.SampleRate * ms / 1000;
}
