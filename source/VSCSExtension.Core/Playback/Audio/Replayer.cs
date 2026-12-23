using Microsoft.Extensions.Logging;
using NAudio.Wave;

using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Playback.Audio;

/// <summary>
/// Replays the recordings, one at a time. A transmission is heard through <see cref="TransmissionOutput"/>, in vatSys's
/// frequency mix, and a line call through <see cref="LineCallOutput"/>, in the lines' mix, so each comes out of the same
/// headset and extra outputs as the real thing, at the vatSys volume. A recording played continuously carries on into
/// the next newer recording when it ends.
/// </summary>
/// <remarks>
/// <para>A recording is decoded, and sped up, as it plays (see <see cref="ReplayStream"/>), so that however long it is,
/// only a few milliseconds of it are ever held decoded.</para>
/// <para>Thread-safe: the UIs' commands arrive on the web server's threads, and the mixers read on the audio threads.</para>
/// </remarks>
public sealed class Replayer
{
    static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(AudioFormat.SampleRate, 1);

    readonly ClipStore store;
    readonly ILogger logger;
    readonly object commands = new(); // one command at a time, so that continuous play never undoes a command
    readonly object sync = new(); // what is playing, which the audio threads read
    Clip? clip;
    ReplayStream? stream;
    bool paused;
    bool continuous;

    /// <param name="store">The recordings.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public Replayer(ClipStore store, ILogger logger)
    {
        this.store = store;
        this.logger = logger;
        TransmissionOutput = new Output(this, lineCalls: false);
        LineCallOutput = new Output(this, lineCalls: true);
    }

    /// <summary>Plays transmissions. The extension puts it in vatSys's frequency mixer.</summary>
    public ISampleProvider TransmissionOutput { get; }

    /// <summary>Plays line calls. The extension puts it in vatSys's lines' mixer.</summary>
    public ISampleProvider LineCallOutput { get; }

    /// <summary>0..2, applied on top of the vatSys output volume.</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>1..2, replay speed (pitch unchanged). Applies from the next recording played.</summary>
    public float Speed { get; set; } = 1f;

    /// <summary>The recording playing or paused, or null if there is none.</summary>
    public ReplayStatus? Status()
    {
        lock (sync)
        {
            if (clip is null || stream is null)
            {
                return null;
            }

            return new ReplayStatus(
                clip,
                paused,
                continuous,
                stream.Position / (double)AudioFormat.SampleRate,
                stream.Length / (double)AudioFormat.SampleRate);
        }
    }

    /// <summary>
    /// Plays <paramref name="recording"/> from the start, instead of any recording playing. Played
    /// <paramref name="continuously"/>, it carries on into the next newer recording when it ends. Does nothing if it has
    /// nothing to play.
    /// </summary>
    public void Play(Clip recording, bool continuously)
    {
        lock (commands)
        {
            Load(recording, continuously);
        }
    }

    /// <summary>
    /// Plays the newest transmission, or line call, with something to play that isn't the controller's own. Does
    /// nothing if there is none.
    /// </summary>
    public void PlayLatest(bool lineCall)
    {
        var latest = store.Snapshot().FirstOrDefault(c => c.IsCoord == lineCall && !c.IsOwn && c.IsPlayable);
        if (latest is not null)
        {
            Play(latest, false);
        }
    }

    /// <summary>Pauses the recording playing. Does nothing if nothing is playing.</summary>
    public void Pause()
    {
        lock (sync)
        {
            if (stream is not null)
            {
                paused = true;
            }
        }
    }

    /// <summary>Carries on with the paused recording. Does nothing if nothing is paused.</summary>
    public void Resume()
    {
        lock (sync)
        {
            paused = false;
        }
    }

    /// <summary>Stops the replay, and continuous play.</summary>
    public void Stop()
    {
        lock (sync)
        {
            Wipe();
        }
    }

    /// <summary>Stops the replay, and continuous play, if it is a transmission.</summary>
    public void StopTransmission() => StopIf(lineCall: false);

    /// <summary>Stops the replay, and continuous play, if it is a line call.</summary>
    public void StopLineCall() => StopIf(lineCall: true);

    void StopIf(bool lineCall)
    {
        lock (sync)
        {
            if (clip is not null && clip.IsCoord == lineCall)
            {
                Wipe();
            }
        }
    }

    // Under commands
    void Load(Clip recording, bool continuously)
    {
        if (!recording.IsPlayable)
        {
            return;
        }

        var loaded = new ReplayStream(recording, Speed);
        if (loaded.Length == 0)
        {
            return;
        }

        lock (sync)
        {
            Wipe();
            clip = recording;
            stream = loaded;
            continuous = continuously;
        }
    }

    // On an audio thread. Always fills the whole block (silence when there's nothing for this mix) so the mixer never
    // drops it.
    int Read(bool lineCalls, float[] buffer, int offset, int count)
    {
        Clip? finished = null;
        lock (sync)
        {
            var written = 0;
            if (stream is not null && clip!.IsCoord == lineCalls && !paused)
            {
                var volume = Volume;
                written = stream.Read(buffer, offset, count);
                for (var i = 0; i < written; i++)
                {
                    buffer[offset + i] *= volume;
                }

                if (stream.Position >= stream.Length || written < count)
                {
                    if (continuous)
                    {
                        finished = clip;
                    }

                    Wipe();
                }
            }

            if (written < count)
            {
                Array.Clear(buffer, offset + written, count - written);
            }
        }

        // Looking through the recordings for the next is too slow to do on the audio thread
        if (finished is not null)
        {
            ThreadPool.QueueUserWorkItem(_ => CarryOn(finished));
        }

        return count;
    }

    void CarryOn(Clip finished)
    {
        try
        {
            lock (commands)
            {
                // Something else started meanwhile
                lock (sync)
                {
                    if (stream is not null)
                    {
                        return;
                    }
                }

                // Newest first, so the next newer is the nearest playable one before it. Nothing if it is no longer kept.
                var items = store.Snapshot();
                var at = -1;
                for (var i = 0; i < items.Count && at < 0; i++)
                {
                    if (ReferenceEquals(items[i], finished))
                    {
                        at = i;
                    }
                }

                for (var next = at - 1; next >= 0; next--)
                {
                    if (!items[next].IsPlayable)
                    {
                        continue;
                    }

                    Load(items[next], true);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("continuous play failed: {Error}", ex.GetType().Name);
        }
    }

    // Under sync. Clears the audio, so a stopped replay leaves nothing in memory.
    void Wipe()
    {
        stream?.Wipe();
        stream = null;
        clip = null;
        paused = false;
        continuous = false;
    }

    sealed class Output(Replayer replayer, bool lineCalls) : ISampleProvider
    {
        public WaveFormat WaveFormat => Format;

        public int Read(float[] buffer, int offset, int count) => replayer.Read(lineCalls, buffer, offset, count);
    }
}

/// <summary>The recording replaying or paused.</summary>
/// <param name="Clip">The recording.</param>
/// <param name="Paused">It is paused.</param>
/// <param name="Continuous">It carries on into the next newer recording when it ends.</param>
/// <param name="Position">How far into it, in seconds at the replay speed.</param>
/// <param name="Length">How long it plays for, in seconds at the replay speed.</param>
public sealed record ReplayStatus(Clip Clip, bool Paused, bool Continuous, double Position, double Length);
