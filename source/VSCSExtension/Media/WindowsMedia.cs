using System.Collections.Generic;
using System.Threading.Tasks;
using System;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Audio;
using Windows.Media.Control;

namespace VSCSExtension.Media;

/// <summary>
/// <see cref="IMediaControl"/> on the Windows media controls (the media panel in the volume flyout):
/// Spotify, browser tabs, Media Player and anything else that shows there. Only sessions that are
/// playing get paused, and on resume only those, and only if they're still paused (so anything you
/// started or stopped yourself in the meantime is left alone).
/// Calls run in order on a background task, never on vatSys's threads. Windows 10 1809 or later;
/// on anything older it logs once and does nothing.
/// </summary>
sealed class WindowsMedia : IMediaControl, IDisposable
{
    static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(3);

    readonly object sync = new object();
    readonly List<GlobalSystemMediaTransportControlsSession> paused = new List<GlobalSystemMediaTransportControlsSession>();
    Task queue = Task.CompletedTask;
    GlobalSystemMediaTransportControlsSessionManager? manager;
    bool unavailable;
    readonly ILogger logger;

    public WindowsMedia(ILogger logger) => this.logger = logger;

    public void PausePlaying() => Enqueue(Pause);

    public void ResumePaused() => Enqueue(Resume);

    public void Forget() => Enqueue(() => { paused.Clear(); return Task.CompletedTask; });

    /// <summary>Waits up to 2 seconds for the queued calls, so that media paused before shutting down is resumed.</summary>
    public void Dispose()
    {
        Task t;
        lock (sync)
        {
            t = queue;
        }

        try { t.Wait(TimeSpan.FromSeconds(2)); } catch { }
    }

    void Enqueue(Func<Task> work)
    {
        lock (sync)
        {
            queue = queue.ContinueWith(async _ =>
            {
                try { await work().ConfigureAwait(false); }
                catch (Exception ex) { logger.LogWarning("media control failed: {Error}", ex.GetType().Name); }
            }, TaskScheduler.Default).Unwrap();
        }
    }

    async Task<GlobalSystemMediaTransportControlsSessionManager?> TryGetManager()
    {
        if (manager != null || unavailable)
        {
            return manager;
        }

        try
        {
            manager = await WithTimeout(GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Older Windows, or the media controls service isn't there.
            unavailable = true;
            logger.LogWarning("Pause Media unavailable: Windows media controls not found ({Error})", ex.GetType().Name);
        }
        return manager;
    }

    async Task Pause()
    {
        var m = await TryGetManager().ConfigureAwait(false);
        if (m == null)
        {
            return;
        }

        foreach (var session in m.GetSessions())
        {
            try
            {
                if (session.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    continue;
                }

                if (await WithTimeout(session.TryPauseAsync().AsTask()).ConfigureAwait(false))
                {
                    paused.Add(session);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning("media pause failed: {Error}", ex.GetType().Name); // that app closed, say; others still pause
            }
        }
    }

    async Task Resume()
    {
        var toResume = paused.ToArray();
        paused.Clear();
        foreach (var session in toResume)
        {
            try
            {
                if (session.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
                {
                    continue;
                }

                await WithTimeout(session.TryPlayAsync().AsTask()).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogWarning("media resume failed: {Error}", ex.GetType().Name);
            }
        }
    }

    static async Task<T> WithTimeout<T>(Task<T> task)
    {
        if (await Task.WhenAny(task, Task.Delay(CallTimeout)).ConfigureAwait(false) != task)
        {
            throw new TimeoutException();
        }

        return await task.ConfigureAwait(false);
    }
}
