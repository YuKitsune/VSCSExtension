using System.Threading;
using System;
using Microsoft.Extensions.Logging;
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
    private readonly Func<object?> getAfvInput;
    private readonly Func<object?> getMumble;
    private readonly OwnTxRecorder ownTx;
    private readonly CoordRecorder coord;
    private readonly ILogger logger;
    private readonly Func<string?> ownCallsign;
    private readonly Func<object?, bool> isCoordSending;
    private readonly object sync = new object();
    private Timer? timer;
    private object? afvInput, coordInput, mumble;
    private Delegate? afvSub, coordSub;
    private readonly Func<bool> mainsNoiseOn;
    private MainsNoise? noise;
    private object? noiseMix;   // the AFV mic mix the noise is currently in, or null
    private bool noiseFailed;

    /// <param name="mainsNoiseOn">The mains background noise is turned on. Read every tick.</param>
    public MicHook(Func<object?> getAfvInput, Func<object?> getMumble, OwnTxRecorder ownTx, CoordRecorder coord, Func<string?> ownCallsign,
                   Func<bool> mainsNoiseOn, ILogger logger, Func<object?, bool>? isCoordSending = null)
    {
        this.mainsNoiseOn = mainsNoiseOn;
        this.isCoordSending = isCoordSending ?? VatSysBridge.IsCoordSending;
        this.getAfvInput = getAfvInput;
        this.getMumble = getMumble;
        this.logger = logger;
        this.ownTx = ownTx;
        this.coord = coord;
        this.ownCallsign = ownCallsign;
        var missing = VatSysBridge.ValidateMicMixer();
        if (missing != null) { noiseFailed = true; logger.LogWarning("mains noise unavailable: {Missing}", missing); }
    }

    public bool AfvHooked { get { lock (sync) return afvSub != null; } }
    public bool CoordHooked { get { lock (sync) return coordSub != null; } }
    /// <summary>True while the mains background noise is in vatSys's AFV mic mix.</summary>
    public bool MainsNoiseActive { get { lock (sync) return noiseMix != null; } }

    public void Start(TimeSpan interval)
    {
        timer = new Timer(_ => { try { Tick(); } catch (Exception ex) { logger.LogWarning("mic tick failed: {Error}", ex.GetType().Name); } },
                          null, TimeSpan.Zero, interval);
    }

    public void Tick()
    {
        lock (sync)
        {
            var a = getAfvInput();
            if (!ReferenceEquals(a, afvInput))
            {
                if (afvSub != null) { try { VatSysBridge.UnsubscribeInput(afvInput!, afvSub); } catch { } }
                afvSub = a == null ? null : VatSysBridge.SubscribeInput(a, (buf, off, len) => ownTx.Feed(buf, off, len), logger);
                afvInput = a;
            }
            UpdateMainsNoise();

            var m = getMumble();
            var c = m == null ? null : VatSysBridge.GetMumbleInputMix(m);
            if (!ReferenceEquals(c, coordInput))
            {
                if (coordSub != null) { try { VatSysBridge.UnsubscribeInput(coordInput!, coordSub); } catch { } }
                coordSub = c == null ? null : VatSysBridge.SubscribeInput(c, OnCoordMic, logger);
                coordInput = c;
            }
            mumble = m;
        }
        ownTx.Tick();
    }

    /// <summary>Keeps the mains noise in the current AFV mic mix while it is on, and out of it while off. Call under sync.</summary>
    private void UpdateMainsNoise()
    {
        object? want = noiseFailed || !mainsNoiseOn() ? null : afvInput;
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
        if (!isCoordSending(mumble)) return;
        coord.Feed(ownCallsign() ?? "You", buf, off, len, own: true);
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
        ownTx.Reset();
    }

    public void Dispose()
    {
        timer?.Dispose();
        Unhook();
    }
}
