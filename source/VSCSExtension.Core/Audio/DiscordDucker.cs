using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System;
using Microsoft.Extensions.Logging;

namespace VSCSExtension.Core.Audio;

/// <summary>Lowers and puts back one app's volume (its Windows volume mixer level).</summary>
public interface IAppVolume
{
    /// <summary>
    /// Sets the app's volume to <paramref name="level"/> (0-1) of what it was before the first call,
    /// including any of its audio that has started since.
    /// </summary>
    /// <returns>How many of the app's audio sessions it lowered.</returns>
    int Duck(float level);

    /// <summary>Puts back the volume it had before <see cref="Duck"/>.</summary>
    void Restore();

    /// <summary>Whether the app is running and has audio to lower, without changing anything.</summary>
    DiscordState Probe();
}

/// <summary>What Duck Discord can see, for the status line on the Media tab.</summary>
public enum DiscordState
{
    /// <summary>Duck Discord is switched off.</summary>
    Off,
    /// <summary>Not looked yet, or the last look failed.</summary>
    Unknown,
    /// <summary>No Discord app running.</summary>
    NotRunning,
    /// <summary>Discord is running but has no audio in the volume mixer yet (it adds it once it first plays something).</summary>
    NoAudio,
    /// <summary>Discord found, ready to lower.</summary>
    Ready,
    /// <summary>Discord is lowered right now.</summary>
    Lowered,
}

/// <summary>
/// "Duck Discord": while the radio is busy (the same as Pause Media), Discord's volume is lowered by the
/// chosen percentage. It comes back once the radio has been quiet for the Resume Media delay (or 2 s
/// when that is "never"), so it doesn't bounce between a call and its readback.
/// </summary>
public sealed class DiscordDucker : IDisposable
{
    /// <summary>The restore delay when Resume Media is "never".</summary>
    public static readonly TimeSpan NeverFallback = TimeSpan.FromSeconds(2);

    /// <summary>While ducked, how often to catch Discord audio that started since (a new call, a reconnect).</summary>
    public static readonly TimeSpan Rescan = TimeSpan.FromSeconds(5);

    /// <summary>While not ducked, how often to look for Discord for the status line.</summary>
    public static readonly TimeSpan ProbeEvery = TimeSpan.FromSeconds(2);

    /// <summary>The longest shutdown waits for Discord's volume to be put back, so vatSys's exit is never held up.</summary>
    public static readonly TimeSpan ShutdownLimit = TimeSpan.FromSeconds(1);

    private readonly IAppVolume app;
    private readonly ILogger logger;
    private readonly Func<bool> enabled;
    private readonly Func<bool> busy;
    private readonly Func<int> percent;
    private readonly Func<TimeSpan?> resumeDelay;
    private readonly Func<DateTime> clock;
    private readonly object sync = new object();
    private Timer? timer;
    private DateTime lastBusyUtc, lastDuckUtc, lastProbeUtc = DateTime.MinValue;
    private volatile DiscordState state = DiscordState.Off;
    private int duckedPercent = -1; // compared as a whole number: on 32-bit vatSys a float like 0.1 can differ from itself
    private int lastCount = -1;

    public DiscordDucker(IAppVolume app, Func<bool> enabled, Func<bool> busy, Func<int> percent, Func<TimeSpan?> resumeDelay, ILogger logger, Func<DateTime>? clock = null)
    {
        this.app = app;
        this.logger = logger;
        this.enabled = enabled;
        this.busy = busy;
        this.percent = percent;
        this.resumeDelay = resumeDelay;
        this.clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>True while this has Discord lowered.</summary>
    public bool Ducked { get; private set; }

    /// <summary>What it can see of Discord right now (updated every couple of seconds while switched on).</summary>
    public DiscordState State => state;

    public void Start(TimeSpan interval) => timer = new Timer(_ => Tick(), null, TimeSpan.Zero, interval);

    public void Tick()
    {
        if (!Monitor.TryEnter(sync)) return;
        try
        {
            var now = clock();
            bool on = enabled();
            bool isBusy = false;
            if (on)
            {
                try { isBusy = busy(); }
                catch (Exception ex) { logger.LogWarning("ducking check failed: {Error}", ex.GetType().Name); }
            }

            if (isBusy) lastBusyUtc = now;

            if (!on && !Ducked)
            {
                state = DiscordState.Off;
                lastProbeUtc = DateTime.MinValue; // look straight away when switched on
                return;
            }

            if (Ducked)
            {
                var delay = resumeDelay() ?? NeverFallback;
                if (!on || (!isBusy && now - lastBusyUtc >= delay))
                {
                    Ducked = false;
                    duckedPercent = -1;
                    lastCount = -1;
                    Safe(app.Restore);
                    logger.LogInformation("Duck Discord: restored");
                    state = on ? DiscordState.Unknown : DiscordState.Off;
                    lastProbeUtc = DateTime.MinValue;
                    return;
                }
                // The amount changed, or Discord may have started more audio since.
                int wanted = Percent();
                if (wanted != duckedPercent || now - lastDuckUtc >= Rescan) Duck(wanted, now);
            }
            else if (isBusy)
            {
                Ducked = true;
                Duck(Percent(), now);
            }
            else if (now - lastProbeUtc >= ProbeEvery)
            {
                lastProbeUtc = now;
                try { state = app.Probe(); }
                catch (Exception ex) { state = DiscordState.Unknown; logger.LogWarning("Discord check failed: {Error}: {Detail}", ex.GetType().Name, ex.Message); }
            }
        }
        finally
        {
            Monitor.Exit(sync);
        }
    }

    private int Percent() => Math.Max(0, Math.Min(100, percent()));

    private void Duck(int byPercent, DateTime now)
    {
        duckedPercent = byPercent;
        float wanted = 1f - byPercent / 100f;
        lastDuckUtc = now; // a failed attempt is tried again at the next rescan, not every tick
        int n = -1;
        Safe(() => n = app.Duck(wanted));
        if (n >= 0 && n != lastCount) logger.LogInformation("Duck Discord: lowered to {Volume:P0} ({Sessions} Discord audio session(s))", wanted, n);
        if (n >= 0) lastCount = n;
        // "Ducked now" only when Discord really was lowered.
        state = n > 0 ? DiscordState.Lowered : n == 0 ? DiscordState.NoAudio : DiscordState.Unknown;
    }

    private void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex) { logger.LogWarning("Discord volume change failed: {Error}: {Detail}", ex.GetType().Name, ex.Message); }
    }

    /// <summary>Stops, and puts Discord's volume back. Windows remembers app volumes, so this matters.</summary>
    public void Dispose()
    {
        timer?.Dispose();
        timer = null;
        bool restore;
        lock (sync)
        {
            restore = Ducked;
            Ducked = false;
        }
        if (!restore) return;
        // On its own thread with a time limit: if Windows audio is slow, vatSys still closes on time.
        var t = new Thread(() => Safe(app.Restore)) { IsBackground = true, Name = "VSCS Discord restore" };
        t.Start();
        t.Join(ShutdownLimit);
    }
}
