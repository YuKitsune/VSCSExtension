using Microsoft.Extensions.Logging;
using VSCSExtension.Core.AudioProcessing;
using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Alerts;

/// <summary>Where the alert tones are heard. The extension plays them through vatSys's alert output.</summary>
public interface IAlertOutput
{
    /// <summary>
    /// Plays the tone once, at <paramref name="volume"/> (0..1) of the alert volume, and returns when it has been
    /// handed over. Make its samples with <see cref="AlertPlayer.Samples"/>. Can throw.
    /// </summary>
    void Play(AlertTone tone, float volume);
}

/// <summary>
/// Plays the handoff tones (Matt's: rising for a handoff to you, falling for your handoff accepted, flat
/// for refused), the Blocked tone and the quack through an <see cref="IAlertOutput"/>. Generated in memory:
/// nothing is read from or written to disk. Calls queue in order on a background task, never blocking vatSys.
/// Publishes <see cref="AlertToneStarted"/> when a tone starts while none is playing, and <see cref="AlertToneEnded"/> when
/// the last one queued ends.
/// </summary>
public sealed class AlertPlayer(IAlertOutput output, IMessageBus bus, TimeProvider time, ILogger logger) : IDisposable
{
    private readonly object sync = new object();
    private Task queue = Task.CompletedTask;
    private DateTime playingUntilUtc;
    private bool playing; // under sync: AlertToneStarted was published, and AlertToneEnded not yet
    private ITimer? ended;

    /// <summary>0..1, applied on top of vatSys's alert volume.</summary>
    public float Volume { get; set; } = 1f;

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    public void Play(AlertTone tone)
    {
        // Playing from now until the tone ends (or, if tones queue up, until the last one does).
        lock (sync)
        {
            var now = Now();
            playingUntilUtc = (playingUntilUtc > now ? playingUntilUtc : now) + LengthOf(tone);
            queue = queue.ContinueWith(_ => PlayNow(tone), TaskScheduler.Default);

            if (!playing)
            {
                playing = true;
                bus.Publish(new AlertToneStarted());
            }

            ended ??= time.CreateTimer(_ => EndIfDone(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            ended.Change(playingUntilUtc - now, Timeout.InfiniteTimeSpan);
        }
    }

    // When the last tone queued should have ended
    private void EndIfDone()
    {
        lock (sync)
        {
            if (!playing) return;
            var now = Now();
            if (now < playingUntilUtc)
            {
                ended?.Change(playingUntilUtc - now, Timeout.InfiniteTimeSpan);
                return;
            }

            playing = false;
            bus.Publish(new AlertToneEnded());
        }
    }

    public void Dispose()
    {
        lock (sync) ended?.Dispose();
    }

    /// <summary>How long each handoff tone lasts.</summary>
    public static TimeSpan Length => TimeSpan.FromMilliseconds(2 * ToneMs + GapMs);

    /// <summary>How long <paramref name="tone"/> lasts.</summary>
    public static TimeSpan LengthOf(AlertTone tone) => tone == AlertTone.Quack ? QuackLength : Length;

    private void PlayNow(AlertTone tone)
    {
        try
        {
            output.Play(tone, Volume);
        }
        catch (Exception ex)
        {
            logger.LogWarning("handoff tone failed: {Error}", ex.GetType().Name);
        }
    }

    // ------------------------------------------------------------------ the tones (Matt's)

    private const int ToneMs = 110, GapMs = 45;

    private static int[] Frequencies(AlertTone tone)
    {
        switch (tone)
        {
            case AlertTone.Accepted: return new[] { 1175, 880 }; // falling
            case AlertTone.Refused: return new[] { 440, 440 };   // flat
            case AlertTone.Blocked: return new[] { 1320, 1320 }; // flat, high: someone blocked you
            default: return new[] { 880, 1175 };                 // rising
        }
    }

    /// <summary>Two 110 ms tones, 45 ms apart, with soft second and third harmonics: interleaved float samples.</summary>
    public static float[] Samples(AlertTone tone, int sampleRate, int channels, float volume = 1f)
    {
        var mono = tone == AlertTone.Quack
            ? QuackSamples(sampleRate)
            : Tones.Sequence(Frequencies(tone), ToneMs, GapMs, sampleRate);
        return Tones.Interleave(mono, channels, volume);
    }

    // ------------------------------------------------------------------ the quack (an easter egg: see Duck Discord)

    /// <summary>
    /// The recorded quack ("Duck Quack - Sound Effect (HD)" by Tabby+Gus. on Freesound, CC0), built into the DLL as a
    /// WAV.
    /// </summary>
    private const string QuackResource = "VSCSExtension.Alerts.quack.wav";

    private static readonly Lazy<TimeSpan> QuackDuration = new Lazy<TimeSpan>(() =>
    {
        try
        {
            using var wav = OpenQuack();
            return wav is null ? TimeSpan.Zero : WavFiles.Duration(wav);
        }
        catch (Exception)
        {
            return TimeSpan.Zero;
        }
    });

    private static TimeSpan QuackLength => QuackDuration.Value;

    private static Stream? OpenQuack() => typeof(AlertPlayer).Assembly.GetManifestResourceStream(QuackResource);

    /// <summary>The quack at <paramref name="sampleRate"/>, mono. Empty if it can't be read.</summary>
    internal static float[] QuackSamples(int sampleRate)
    {
        try
        {
            using var wav = OpenQuack();
            return wav is null ? [] : WavFiles.ReadMono(wav, sampleRate);
        }
        catch (Exception)
        {
            // Built into the DLL, so this only fails with a broken build. The easter egg is silent then.
            return [];
        }
    }

    /// <summary>The tone as a 16-bit WAV in memory, for Windows' default output.</summary>
    public static MemoryStream Wav(AlertTone tone, int sampleRate, short channels, float volume = 1f) =>
        WavFiles.Write(Samples(tone, sampleRate, channels, volume), sampleRate, channels);
}
