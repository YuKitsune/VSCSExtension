using System.Threading;
using System;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.VatSys.Hooks;

/// <summary>
/// Listens to your own mic exactly as vatSys sends it: the AFV mic (recorded while PTT is held)
/// and the coord mic (recorded while vatSys is sending it to an open line). Read-only towards
/// vatSys: one event handler on each, re-attached when vatSys restarts its audio, removed on Unhook.
/// The one exception is the Tx Hum: a faint mains hum source added to vatSys's AFV mic mixer, so it goes
/// out with your frequency transmissions (never on lines). Moved across when vatSys restarts its audio,
/// removed on Unhook.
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
    private TxHum? hum;
    private object? humMix;   // the AFV mic mix the hum is currently in, or null
    private bool humFailed;

    public MicHook(Func<object?> getAfvInput, Func<object?> getMumble, OwnTxRecorder ownTx, CoordRecorder coord, Func<string?> ownCallsign,
                   ILogger logger, Func<object?, bool>? isCoordSending = null)
    {
        this.isCoordSending = isCoordSending ?? VatSysBridge.IsCoordSending;
        this.getAfvInput = getAfvInput;
        this.getMumble = getMumble;
        this.logger = logger;
        this.ownTx = ownTx;
        this.coord = coord;
        this.ownCallsign = ownCallsign;
        var missing = VatSysBridge.ValidateMicMixer();
        if (missing != null) { humFailed = true; logger.LogWarning("tx hum unavailable: {Missing}", missing); }
    }

    public bool AfvHooked { get { lock (sync) return afvSub != null; } }
    public bool CoordHooked { get { lock (sync) return coordSub != null; } }
    /// <summary>True while the Tx Hum is in vatSys's AFV mic mix.</summary>
    public bool HumActive { get { lock (sync) return humMix != null; } }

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
            UpdateHum();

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

    /// <summary>Keeps the hum in the current AFV mic mix. Call under sync.</summary>
    private void UpdateHum()
    {
        object? want = humFailed ? null : afvInput;
        if (ReferenceEquals(want, humMix)) return;
        RemoveHum();
        if (want == null) return;
        try
        {
            var fmt = VatSysBridge.GetInputMixFormat(want);
            hum = new TxHum(fmt.SampleRate, fmt.Channels);
            VatSysBridge.AddInputMixSource(want, hum);
            humMix = want;
        }
        catch (Exception ex)
        {
            // Don't retry every tick: a vatSys that refuses it once will refuse it again.
            humFailed = true;
            hum = null;
            logger.LogWarning("tx hum unavailable: {Error}", (ex.InnerException ?? ex).GetType().Name);
        }
    }

    private void RemoveHum()
    {
        if (humMix != null && hum != null) { try { VatSysBridge.RemoveInputMixSource(humMix, hum); } catch { } }
        humMix = null;
        hum = null;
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
            RemoveHum();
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
