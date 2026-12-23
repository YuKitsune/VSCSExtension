using System;
using System.Collections.Generic;
using System.Linq;

namespace VSCSExtension.Core.Playback.Audio;

/// <summary>
/// Holds the recent recordings, transmissions and line calls, in memory only. Each kind is wiped after its own keep
/// time. Nothing here is ever written to disk, logged, or exported.
/// </summary>
public sealed class ClipStore
{
    /// <summary>The longest transmissions are kept, whatever the settings say.</summary>
    public static readonly TimeSpan TransmissionCap = TimeSpan.FromMinutes(5);

    /// <summary>The longest line calls are kept, whatever the settings say.</summary>
    public static readonly TimeSpan LineCallCap = TimeSpan.FromMinutes(10);

    /// <summary>Safety cap so a stuck stream can't grow memory without limit.</summary>
    public const int MaxClips = 200;

    readonly object sync = new object();
    readonly List<Clip> clips = new List<Clip>();
    readonly TimeProvider time;
    TimeSpan transmissionRetention = TransmissionCap;
    TimeSpan lineCallRetention = LineCallCap;
    long nextId;

    /// <param name="time">The time, which recordings expire by.</param>
    public ClipStore(TimeProvider time)
    {
        this.time = time;
    }

    public event EventHandler? Changed;

    /// <summary>How long transmissions are kept, up to <see cref="TransmissionCap"/>.</summary>
    public TimeSpan TransmissionRetention
    {
        get { lock (sync)
            {
                return transmissionRetention;
            }
        }
        set
        {
            lock (sync)
            {
                transmissionRetention = Limit(value, TransmissionCap);
            }

            Prune();
        }
    }

    /// <summary>How long line calls are kept, up to <see cref="LineCallCap"/>.</summary>
    public TimeSpan LineCallRetention
    {
        get { lock (sync)
            {
                return lineCallRetention;
            }
        }
        set
        {
            lock (sync)
            {
                lineCallRetention = Limit(value, LineCallCap);
            }

            Prune();
        }
    }

    static TimeSpan Limit(TimeSpan value, TimeSpan cap) =>
        value <= TimeSpan.Zero ? TimeSpan.FromMinutes(1) : value > cap ? cap : value;

    bool isRetainingNew;

    /// <summary>
    /// AFK: while on, recordings added are retained (never expire). Turned off, the retained recordings' keep time starts
    /// from then, so they go the usual retention after AFK ends. Recordings from before AFK expire as normal.
    /// </summary>
    public bool IsRetainingNew
    {
        get { lock (sync)
            {
                return isRetainingNew;
            }
        }
        set => SetRetainingNew(value);
    }

    void SetRetainingNew(bool isRetaining)
    {
        var nowUtc = Now();
        lock (sync)
        {
            if (isRetainingNew == isRetaining)
            {
                return;
            }

            isRetainingNew = isRetaining;
            if (!isRetaining)
            {
                foreach (var c in clips.Where(c => c.IsRetained))
                {
                    c.IsRetained = false;
                    c.KeepFromUtc = nowUtc;
                }
            }
        }
        Prune();
    }

    DateTime Now() => time.GetUtcNow().UtcDateTime;

    public long NextId() => System.Threading.Interlocked.Increment(ref nextId);

    public void Add(Clip clip)
    {
        lock (sync)
        {
            if (isRetainingNew)
            {
                clip.IsRetained = true;
            }

            clips.Add(clip);
            clips.Sort((a, b) => a.EndUtc.CompareTo(b.EndUtc));
            while (clips.Count > MaxClips)
            {
                clips[0].Wipe();
                clips.RemoveAt(0);
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Remove(Clip clip)
    {
        bool removed;
        lock (sync)
        {
            removed = clips.Remove(clip);
        }

        clip.Wipe();
        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool Contains(long id)
    {
        lock (sync)
        {
            return clips.Exists(c => c.Id == id);
        }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Clip> Snapshot()
    {
        lock (sync)
        {
            return clips.AsEnumerable().Reverse().ToList();
        }
    }

    public int Count { get { lock (sync) { return clips.Count; } } }

    /// <summary>Wipes the recordings kept longer than the retention.</summary>
    public void Prune()
    {
        var nowUtc = Now();
        bool changed = false;
        lock (sync)
        {
            for (int i = clips.Count - 1; i >= 0; i--)
            {
                var c = clips[i];
                var cutoff = nowUtc - (c.IsCoord ? lineCallRetention : transmissionRetention);
                if (!c.IsRetained && (c.KeepFromUtc > c.EndUtc ? c.KeepFromUtc : c.EndUtc) < cutoff)
                {
                    clips[i].Wipe();
                    clips.RemoveAt(i);
                    changed = true;
                }
            }
        }
        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Wipes every recording.</summary>
    public void Clear() => Clear(_ => true);

    /// <summary>Wipes the transmissions, and keeps the line calls.</summary>
    public void ClearTransmissions() => Clear(c => !c.IsCoord);

    void Clear(Predicate<Clip> which)
    {
        lock (sync)
        {
            foreach (var c in clips.Where(c => which(c)))
            {
                c.Wipe();
            }

            clips.RemoveAll(which);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
