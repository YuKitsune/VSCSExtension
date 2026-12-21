using System.Text;
using Microsoft.Extensions.Logging;

namespace VSCSExtension.Core.Alerts;

public enum AlertTone { Incoming, Accepted, Refused, Blocked, Quack }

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
/// </summary>
public sealed class AlertPlayer(IAlertOutput output, TimeProvider time, ILogger logger)
{
    private readonly object sync = new object();
    private Task queue = Task.CompletedTask;
    private DateTime playingUntilUtc;

    /// <summary>0..1, applied on top of vatSys's alert volume.</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>True while a tone is playing (for Pause Media).</summary>
    public bool IsPlaying { get { lock (sync) return Now() < playingUntilUtc; } }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    public void Play(AlertTone tone)
    {
        // Busy from now until the tone ends (or, if tones queue up, until the last one does).
        lock (sync)
        {
            var now = Now();
            playingUntilUtc = (playingUntilUtc > now ? playingUntilUtc : now) + LengthOf(tone);
            queue = queue.ContinueWith(_ => PlayNow(tone), TaskScheduler.Default);
        }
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
        if (tone == AlertTone.Quack) return QuackSamples(sampleRate, channels, volume);
        var freqs = Frequencies(tone);
        int toneSamples = sampleRate * ToneMs / 1000;
        int gapSamples = sampleRate * GapMs / 1000;
        int frames = freqs.Length * toneSamples + (freqs.Length - 1) * gapSamples;
        var data = new float[frames * channels];
        int frame = 0;
        for (int t = 0; t < freqs.Length; t++)
        {
            for (int i = 0; i < toneSamples; i++, frame++)
            {
                double envelope = Math.Min(1.0, Math.Min(i / 40.0, (toneSamples - i) / 40.0));
                double phase = 2.0 * Math.PI * freqs[t] * i / sampleRate;
                double sample = (Math.Sin(phase) + 0.25 * Math.Sin(2 * phase) + 0.10 * Math.Sin(3 * phase)) * envelope;
                float v = (float)(sample * 14000 / 32768.0 * volume);
                for (int c = 0; c < channels; c++) data[frame * channels + c] = v;
            }
            if (t < freqs.Length - 1) frame += gapSamples; // silence
        }
        return data;
    }

    // ------------------------------------------------------------------ the quack (an easter egg: see Duck Discord)

    /// <summary>
    /// The recorded quack ("Duck Quack - Sound Effect (HD)" by Tabby+Gus. on Freesound, CC0), built into the
    /// DLL as a mono 16-bit WAV and read once into memory. Empty if it can't be read.
    /// </summary>
    private static readonly Lazy<(float[] mono, int rate)> Quack = new Lazy<(float[], int)>(LoadQuack);

    private static TimeSpan QuackLength =>
        Quack.Value.rate > 0 ? TimeSpan.FromSeconds(Quack.Value.mono.Length / (double)Quack.Value.rate) : TimeSpan.Zero;

    private static (float[], int) LoadQuack()
    {
        try
        {
            using (var s = typeof(AlertPlayer).Assembly.GetManifestResourceStream("VSCSExtension.Alerts.quack.wav"))
                return s == null ? (new float[0], 0) : ReadMonoWav(s);
        }
        catch (Exception)
        {
            // Built into the DLL, so this only fails with a broken build. The easter egg is silent then.
            return (new float[0], 0);
        }
    }

    /// <summary>Reads a 16-bit PCM WAV, mixing it to mono floats.</summary>
    internal static (float[] mono, int rate) ReadMonoWav(Stream stream)
    {
        using (var r = new BinaryReader(stream, Encoding.ASCII, true))
        {
            if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("not RIFF");
            r.ReadInt32();
            if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("not WAVE");
            int channels = 0, rate = 0, bits = 0;
            while (stream.Position + 8 <= stream.Length)
            {
                string id = new string(r.ReadChars(4));
                int size = r.ReadInt32();
                long next = stream.Position + size + (size & 1);
                if (id == "fmt ")
                {
                    if (r.ReadInt16() != 1) throw new InvalidDataException("not PCM");
                    channels = r.ReadInt16();
                    rate = r.ReadInt32();
                    r.ReadInt32();
                    r.ReadInt16();
                    bits = r.ReadInt16();
                }
                else if (id == "data")
                {
                    if (bits != 16 || channels < 1) throw new InvalidDataException("not 16-bit");
                    int frames = size / 2 / channels;
                    var mono = new float[frames];
                    for (int i = 0; i < frames; i++)
                    {
                        int sum = 0;
                        for (int c = 0; c < channels; c++) sum += r.ReadInt16();
                        mono[i] = sum / (float)channels / 32768f;
                    }
                    return (mono, rate);
                }
                stream.Position = next;
            }
            throw new InvalidDataException("no data");
        }
    }

    /// <summary>The quack at <paramref name="sampleRate"/> (linear resampling), interleaved float samples.</summary>
    internal static float[] QuackSamples(int sampleRate, int channels, float volume = 1f)
    {
        var (mono, rate) = Quack.Value;
        if (rate <= 0 || mono.Length == 0) return new float[0];
        int frames = (int)((long)mono.Length * sampleRate / rate);
        var data = new float[frames * channels];
        double step = (double)rate / sampleRate;
        for (int i = 0; i < frames; i++)
        {
            double pos = i * step;
            int j = (int)pos;
            double f = pos - j;
            double a = mono[Math.Min(j, mono.Length - 1)], b = mono[Math.Min(j + 1, mono.Length - 1)];
            float v = (float)((a + (b - a) * f) * volume);
            for (int c = 0; c < channels; c++) data[i * channels + c] = v;
        }
        return data;
    }

    /// <summary>The tone as a 16-bit WAV in memory, for Windows' default output.</summary>
    public static MemoryStream Wav(AlertTone tone, int sampleRate, short channels, float volume = 1f)
    {
        var samples = Samples(tone, sampleRate, channels, volume);
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.ASCII, true))
        {
            int dataLength = samples.Length * 2;
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + dataLength);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write(channels);
            w.Write(sampleRate);
            w.Write(sampleRate * channels * 2);
            w.Write((short)(channels * 2));
            w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(dataLength);
            foreach (var s in samples) w.Write((short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(s * 32768))));
        }
        stream.Position = 0;
        return stream;
    }
}
