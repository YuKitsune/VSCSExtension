using NAudio.Wave;

namespace VSCSExtension.Core.SayAgain.Audio;

/// <summary>
/// Plays a clip into one of vatSys's own mixers (Audio for VATSIM's for frequency calls, the lines' for coord), so it
/// comes out of the same headset and extra outputs at the vatSys volume. Always returns a full block (silence when
/// idle) so the mixer never drops it.
/// </summary>
public sealed class ReplayPlayer : ISampleProvider
{
    readonly object sync = new();
    float[]? pcm;
    int position;
    bool paused;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioFormat.SampleRate, 1);

    /// <summary>0..2, applied on top of the vatSys output volume.</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>1..2, playback speed (pitch unchanged). Applies from the next call played.</summary>
    public float Speed { get; set; } = 1f;

    /// <summary>The clip now playing or paused, or null.</summary>
    public Clip? PlayingClip { get; private set; }

    public bool IsPlaying
    {
        get
        {
            lock (sync) return pcm is not null;
        }
    }

    /// <summary>A clip is loaded but held where it stopped.</summary>
    public bool IsPaused
    {
        get
        {
            lock (sync) return pcm is not null && paused;
        }
    }

    /// <summary>How far through the loaded clip, 0..1 (0 when nothing is loaded).</summary>
    public double Progress
    {
        get
        {
            lock (sync) return pcm is null || pcm.Length == 0 ? 0 : position / (double)pcm.Length;
        }
    }

    /// <summary>Where it is in the loaded clip and how long it plays for, in seconds at the replay speed.</summary>
    public (double Position, double Length) Time
    {
        get
        {
            lock (sync)
            {
                return pcm is null
                    ? (0, 0)
                    : (position / (double)AudioFormat.SampleRate, pcm.Length / (double)AudioFormat.SampleRate);
            }
        }
    }

    public event EventHandler? PlaybackStarted;

    /// <summary>Stopped, or played to its end. Raised after <see cref="Finished"/> for a clip that played to its end.</summary>
    public event EventHandler? PlaybackStopped;

    /// <summary>A clip played to its end (not stopped). Raised on the audio thread.</summary>
    public event EventHandler<Clip>? Finished;

    public event EventHandler? PausedChanged;

    public void Play(Clip clip)
    {
        if (clip.IsSilent) return;
        var decoded = clip.Decode();
        if (decoded is null || decoded.Length == 0) return;
        var stretched = TimeStretch.Apply(decoded, Speed);
        if (!ReferenceEquals(stretched, decoded)) Array.Clear(decoded, 0, decoded.Length);
        lock (sync)
        {
            Wipe();
            pcm = stretched;
            position = 0;
            paused = false;
            PlayingClip = clip;
        }

        PlaybackStarted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Holds the current clip where it is. Does nothing if nothing is playing.</summary>
    public void Pause() => SetPaused(true);

    /// <summary>Carries on from where it was paused.</summary>
    public void Resume() => SetPaused(false);

    void SetPaused(bool value)
    {
        bool changed;
        lock (sync)
        {
            changed = pcm is not null && paused != value;
            if (changed) paused = value;
        }

        if (changed) PausedChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Moves the clip playing (or paused) on or back by <paramref name="seconds"/> of what is heard, staying inside it.
    /// Does nothing if nothing is loaded.
    /// </summary>
    public void Seek(double seconds)
    {
        lock (sync)
        {
            if (pcm is null) return;
            var moved = position + (long)Math.Round(seconds * AudioFormat.SampleRate);
            // Fast forward stops just short of the end, so the clip does not finish under the controller's finger
            position = (int)Math.Max(0, Math.Min(pcm.Length - 1, moved));
        }
    }

    public void Stop()
    {
        bool was;
        lock (sync)
        {
            was = pcm is not null;
            Wipe();
        }

        if (was) PlaybackStopped?.Invoke(this, EventArgs.Empty);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        Clip? finished = null;
        lock (sync)
        {
            var written = 0;
            if (pcm is not null && !paused)
            {
                var volume = Volume;
                var n = Math.Min(count, pcm.Length - position);
                for (var i = 0; i < n; i++) buffer[offset + i] = pcm[position + i] * volume;
                position += n;
                written = n;
                if (position >= pcm.Length)
                {
                    finished = PlayingClip;
                    Wipe();
                }
            }

            if (written < count) Array.Clear(buffer, offset + written, count - written);
        }

        if (finished is not null)
        {
            Finished?.Invoke(this, finished);
            PlaybackStopped?.Invoke(this, EventArgs.Empty);
        }

        return count;
    }

    void Wipe()
    {
        if (pcm is not null) Array.Clear(pcm, 0, pcm.Length);
        pcm = null;
        position = 0;
        paused = false;
        PlayingClip = null;
    }
}
