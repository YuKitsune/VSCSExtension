using System;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.VatSys.Hooks;

/// <summary>
/// Listens to your own mic exactly as vatSys sends it: the AFV mic (recorded while PTT is held)
/// and the coord mic (recorded while vatSys is sending it to an open line). Read-only towards
/// vatSys: one event handler on each, re-attached when vatSys restarts its audio, removed on Unhook.
/// The one exception is the mains background noise (<see cref="MainsNoise"/>), when it is turned on: a faint mains hum
/// added to vatSys's AFV mic mixer, so it goes out with your frequency transmissions (never on lines). Moved across when
/// vatSys restarts its audio, and removed when it is turned off or on Unhook.
/// </summary>
internal sealed class MicHook : IDisposable
{
    private readonly OwnVoiceInput ownVoice;
    private readonly ICaptureWriter writer;
    private readonly bool lineCalls;
    private readonly object lineSync = new object();
    private short[] lineSamples = new short[4800]; // under lineSync
    private readonly ILogger logger;
    private readonly object sync = new object();
    private object? afvInput, coordInput, mumble;
    private Delegate? afvSub, coordSub;
    private readonly IEffectsState effects;
    private MainsNoise? noise;
    private object? noiseMix;   // the AFV mic mix the noise is currently in, or null
    private bool noiseFailed;

    /// <param name="ownVoice">Writes the controller's frequency transmissions.</param>
    /// <param name="writer">Where what the controller says goes.</param>
    /// <param name="lineCalls">Line calls are captured: the controller's side of one is written.</param>
    /// <param name="effects">Whether the mains background noise is turned on. Read every tick.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public MicHook(OwnVoiceInput ownVoice, ICaptureWriter writer, bool lineCalls, IEffectsState effects, ILogger logger)
    {
        this.effects = effects;
        this.logger = logger;
        this.ownVoice = ownVoice;
        this.writer = writer;
        this.lineCalls = lineCalls;
        var missing = VatSysBridge.ValidateMicMixer();
        if (missing != null) { noiseFailed = true; logger.LogWarning("mains noise unavailable: {Missing}", missing); }
    }

    public void Tick()
    {
        lock (sync)
        {
            var a = VatSysBridge.GetAfvInputMix();
            if (!ReferenceEquals(a, afvInput))
            {
                if (afvSub != null) { try { VatSysBridge.UnsubscribeInput(afvInput!, afvSub); } catch { } }
                afvSub = a == null ? null : VatSysBridge.SubscribeInput(a, ownVoice.Feed, logger);
                afvInput = a;
            }
            UpdateMainsNoise();

            var m = VatSysBridge.GetMumble();
            var c = m == null ? null : VatSysBridge.GetMumbleInputMix(m);
            if (!ReferenceEquals(c, coordInput))
            {
                if (coordSub != null) { try { VatSysBridge.UnsubscribeInput(coordInput!, coordSub); } catch { } }
                coordSub = c == null ? null : VatSysBridge.SubscribeInput(c, OnCoordMic, logger);
                coordInput = c;
            }
            mumble = m;
        }
        ownVoice.Tick();
    }

    /// <summary>Keeps the mains noise in the current AFV mic mix while it is on, and out of it while off. Call under sync.</summary>
    private void UpdateMainsNoise()
    {
        object? want = noiseFailed || !effects.Settings.MainsNoise ? null : afvInput;
        if (ReferenceEquals(want, noiseMix)) return;
        RemoveMainsNoise();
        if (want == null) return;
        try
        {
            var fmt = VatSysBridge.GetInputMixFormat(want);
            noise = new MainsNoise(fmt.SampleRate, fmt.Channels);
            VatSysBridge.AddInputMixSource(want, noise);
            noiseMix = want;
        }
        catch (Exception ex)
        {
            // Don't retry every tick: a vatSys that refuses it once will refuse it again.
            noiseFailed = true;
            noise = null;
            logger.LogWarning("mains noise unavailable: {Error}", (ex.InnerException ?? ex).GetType().Name);
        }
    }

    private void RemoveMainsNoise()
    {
        if (noiseMix != null && noise != null) { try { VatSysBridge.RemoveInputMixSource(noiseMix, noise); } catch { } }
        noiseMix = null;
        noise = null;
    }

    private void OnCoordMic(byte[] buf, int off, int len)
    {
        // vatSys captures the mic all the time; only what it actually sends to an open line counts.
        if (!lineCalls || !VatSysBridge.IsCoordSending(mumble)) return;
        lock (lineSync)
        {
            if (lineSamples.Length < len / 2) lineSamples = new short[len / 2];
            writer.Audio(SourceId.OwnLine, lineSamples, CaptureFormat.FromPcm16(buf, off, len, lineSamples));
        }
    }

    public void Unhook()
    {
        lock (sync)
        {
            if (afvSub != null) { try { VatSysBridge.UnsubscribeInput(afvInput!, afvSub); } catch { } }
            if (coordSub != null) { try { VatSysBridge.UnsubscribeInput(coordInput!, coordSub); } catch { } }
            RemoveMainsNoise();
            afvSub = coordSub = null;
            afvInput = coordInput = mumble = null;
        }
        writer.Gone(SourceId.OwnFrequency);
    }

    public void Dispose()
    {
        Unhook();
    }
}
