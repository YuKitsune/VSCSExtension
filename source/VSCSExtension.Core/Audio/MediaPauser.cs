using System.Threading;
using System;
using Microsoft.Extensions.Logging;

namespace VSCSExtension.Core.Audio;

/// <summary>Pauses and resumes other apps' media (the Windows media controls).</summary>
public interface IMediaControl
{
    /// <summary>Pauses whatever is playing and remembers it.</summary>
    void PausePlaying();

    /// <summary>Plays again what <see cref="PausePlaying"/> paused, if it's still paused.</summary>
    void ResumePaused();

    /// <summary>Forgets what was paused, leaving it paused.</summary>
    void Forget();
}

/// <summary>
/// "Pause Media": while the radio is busy (receiving, transmitting or a hotline/coldline open),
/// other apps' media is paused. It resumes once the radio has been quiet for the resume delay
/// (1-5 s, so it doesn't flicker on and off between a transmission and its readback), or with no delay
/// ("never") it stays paused for you to resume yourself.
/// </summary>
public sealed class MediaPauser : IDisposable
{
    private readonly IMediaControl media;
    private readonly ILogger logger;
    private readonly IEffectsState effects;
    private readonly TimeProvider time;
    private readonly object sync = new object();
    private ITimer? timer;
    private DateTime lastBusyUtc;

    public MediaPauser(IMediaControl media, IEffectsState effects, TimeProvider time, ILogger logger)
    {
        this.media = media;
        this.effects = effects;
        this.time = time;
        this.logger = logger;
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    /// <summary>True while this has media paused.</summary>
    public bool Paused { get; private set; }

    public void Start(TimeSpan interval) => timer = time.CreateTimer(_ => Tick(), null, TimeSpan.Zero, interval);

    public void Tick()
    {
        if (!Monitor.TryEnter(sync)) return;
        try
        {
            var now = Now();
            var settings = effects.Settings;
            bool on = settings.PauseMedia;
            bool isBusy = false;
            if (on)
            {
                try { isBusy = effects.RadioBusy; }
                catch (Exception ex) { logger.LogWarning("media pause check failed: {Error}", ex.GetType().Name); }
            }

            if (isBusy)
            {
                lastBusyUtc = now;
                if (!Paused)
                {
                    Paused = true;
                    media.PausePlaying();
                }
            }
            else if (Paused)
            {
                var delay = settings.MediaResumeDelay();
                if (!on || (delay.HasValue && now - lastBusyUtc >= delay.Value))
                {
                    Paused = false;
                    media.ResumePaused();
                }
                else if (!delay.HasValue)
                {
                    // Never resume: leave it paused, ready to pause whatever you play next.
                    Paused = false;
                    media.Forget();
                }
            }
        }
        finally
        {
            Monitor.Exit(sync);
        }
    }

    /// <summary>Stops, and puts back anything still paused.</summary>
    public void Dispose()
    {
        timer?.Dispose();
        timer = null;
        lock (sync)
        {
            if (Paused)
            {
                Paused = false;
                media.ResumePaused();
            }
        }
    }
}
