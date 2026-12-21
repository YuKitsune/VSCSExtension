using System;
using System.Collections.Generic;
using System.Linq;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Session;

namespace VSCSExtension.Core.Playback.Audio;

/// <summary>
/// Records your own frequency transmissions: all your AFV mic audio while PTT is held on a transmit
/// frequency, one clip per press. No noise gate or minimum length: however quiet or short, it's kept.
/// Called on vatSys's mic capture thread with the same audio AFV encodes and sends.
/// </summary>
public sealed class OwnTxRecorder
{
    public static readonly int MaxClipSamples = AudioFormat.SampleRate * 90;
    public static readonly TimeSpan StreamTimeout = TimeSpan.FromMilliseconds(400);

    private readonly object sync = new object();
    private readonly IRecordingSink sink;
    private readonly IMicrophone microphone;
    private readonly IRadioProvider radio;
    private readonly ISessionProvider session;
    private readonly TimeProvider time;
    private float gain = 1f;

    private short[]? clip;
    private int clipLen;
    private DateTime startUtc;
    private IReadOnlyList<uint> frequenciesHz = [];
    private string callsign = "You";
    private string? positionId;
    private DateTime lastAudioUtc;
    private bool ignoringPress; // PTT held but nothing is being transmitted (no transmit frequency)

    /// <param name="sink">Where each transmission goes.</param>
    /// <param name="microphone">Whether a transmission is going out, and the microphone's gain.</param>
    /// <param name="radio">The frequencies transmitted on, read when push to talk goes down.</param>
    /// <param name="session">The controller's callsign and position ID, read when push to talk goes down.</param>
    /// <param name="time">The time.</param>
    public OwnTxRecorder(IRecordingSink sink, IMicrophone microphone, IRadioProvider radio, ISessionProvider session,
                         TimeProvider time)
    {
        this.sink = sink;
        this.microphone = microphone;
        this.radio = radio;
        this.session = session;
        this.time = time;
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    public bool IsRecording { get { lock (sync) return clip != null; } }

    // Counts for the status line, so a missing transmission can be traced (no audio or callsigns kept).
    private bool wasTransmitting;
    /// <summary>PTT presses seen (while connected to AFV).</summary>
    public int Presses { get; private set; }
    /// <summary>Presses with no frequency set to transmit.</summary>
    public int NoTransmitFrequency { get; private set; }
    /// <summary>Transmissions handed on to be stored.</summary>
    public int Recorded { get; private set; }

    /// <summary>16-bit little-endian mono 48 kHz mic audio.</summary>
    public void Feed(byte[] pcm16, int offset, int byteCount)
    {
        var now = Now();
        bool tx = microphone.SendingOnFrequency;
        var done = new List<RawRecording>(1);
        lock (sync)
        {
            lastAudioUtc = now;
            if (!tx)
            {
                ignoringPress = false;
                var r = Finish(now);
                if (r != null) done.Add(r);
            }
            else if (clip == null && (ignoringPress || !Begin(now)))
            {
                if (!ignoringPress) NoTransmitFrequency++;
                // PTT held but this press transmits nothing (no frequency set to transmit): wait for release.
                ignoringPress = true;
            }
            else
            {
                int samples = byteCount / 2;
                Ensure(samples);
                for (int i = 0; i < samples; i++)
                {
                    short v = (short)(pcm16[offset + 2 * i] | (pcm16[offset + 2 * i + 1] << 8));
                    float x = v * gain / AudioFormat.StorageHeadroom;
                    clip![clipLen++] = (short)(x > short.MaxValue ? short.MaxValue : x < short.MinValue ? short.MinValue : x);
                }
                if (clipLen >= MaxClipSamples)
                {
                    var r = Finish(now);
                    if (r != null) done.Add(r);
                }
            }
        }
        foreach (var r in done) sink.Add(r);
    }

    /// <summary>Closes the clip if PTT was released or the mic stopped. Call regularly.</summary>
    public void Tick()
    {
        var now = Now();
        RawRecording? r = null;
        lock (sync)
        {
            bool tx = microphone.SendingOnFrequency;
            if (tx && !wasTransmitting) Presses++;
            wasTransmitting = tx;
            if (clip != null && (!tx || now - lastAudioUtc > StreamTimeout)) r = Finish(now);
        }
        if (r != null) sink.Add(r);
    }

    public void Reset()
    {
        lock (sync)
        {
            if (clip != null) Array.Clear(clip, 0, clip.Length);
            clip = null;
            clipLen = 0;
        }
    }

    /// <summary>Starts a clip. Returns false (and records nothing) when no frequency is set to transmit.</summary>
    private bool Begin(DateTime now)
    {
        clip = new short[AudioFormat.SampleRate * 8];
        clipLen = 0;
        startUtc = now;
        // AFV boosts or cuts the mic by the vatSys input volume (dB) before sending: match what was sent.
        try { gain = (float)Math.Pow(10, Math.Max(-18f, Math.Min(18f, microphone.GainDb)) / 20.0); }
        catch { gain = 1f; }
        try
        {
            frequenciesHz = radio.GetStations().Where(s => s.Transmit && s.Frequency != 0).Select(s => s.Frequency).Distinct().ToList();
            var controller = session.GetSession();
            callsign = string.IsNullOrEmpty(controller.Callsign) ? "You" : controller.Callsign!;
            positionId = string.IsNullOrWhiteSpace(controller.PositionId) ? null : controller.PositionId;
        }
        catch
        {
            frequenciesHz = [];
            callsign = "You";
            positionId = null;
        }
        if (frequenciesHz.Count == 0)
        {
            // PTT pressed but nothing goes out (e.g. connected as an observer): not a transmission.
            Array.Clear(clip, 0, clip.Length);
            clip = null;
            return false;
        }
        return true;
    }

    private void Ensure(int more)
    {
        if (clip is null || clipLen + more <= clip.Length) return;
        var bigger = new short[Math.Max(clip.Length * 2, clipLen + more)];
        Array.Copy(clip, bigger, clipLen);
        Array.Clear(clip, 0, clipLen);
        clip = bigger;
    }

    private RawRecording? Finish(DateTime now)
    {
        if (clip == null) return null;
        var pcm = clip;
        int len = clipLen;
        clip = null;
        clipLen = 0;
        if (len == 0)
        {
            Array.Clear(pcm, 0, pcm.Length);
            return null;
        }
        Recorded++;
        return new RawRecording
        {
            Pcm = pcm,
            Length = len,
            StartUtc = startUtc,
            EndUtc = startUtc + TimeSpan.FromSeconds(len / (double)AudioFormat.SampleRate),
            FrequencyHz = frequenciesHz[0],
            Callsigns = [callsign],
            Participants = frequenciesHz.Select(hz => (Participant)new FrequencyParticipant(callsign, positionId, hz)).ToList(),
            Blocked = false,
            IsOwn = true,
        };
    }
}
