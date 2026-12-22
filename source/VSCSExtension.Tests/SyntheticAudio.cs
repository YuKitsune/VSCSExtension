using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Tests;

/// <summary>Audio made up for the tests: tones for speech, low noise for a line's open mic, and silence.</summary>
static class SyntheticAudio
{
    /// <summary>10 ms, the block the recorders are fed in.</summary>
    public const int Block = AudioFormat.SampleRate / 100;

    public static int Samples(double seconds) => (int)Math.Round(seconds * AudioFormat.SampleRate);

    /// <summary>A 1 kHz tone at <paramref name="amplitude"/> (real level: 1 is full scale).</summary>
    public static float[] Tone(double seconds, double amplitude = 0.5)
    {
        var samples = new float[Samples(seconds)];
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)(amplitude * Math.Sin(2 * Math.PI * 1000 * i / AudioFormat.SampleRate));
        return samples;
    }

    public static float[] Silence(double seconds) => new float[Samples(seconds)];

    /// <summary>Steady noise at about <paramref name="amplitude"/>, the same every time.</summary>
    public static float[] Noise(double seconds, double amplitude = 0.001)
    {
        var random = new Random(1);
        var samples = new float[Samples(seconds)];
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)(amplitude * (random.NextDouble() * 2 - 1));
        return samples;
    }

    /// <summary>16-bit little-endian PCM, as vatSys's microphones and Mumble give it.</summary>
    public static byte[] Pcm16(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var v = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(samples[i] * short.MaxValue)));
            bytes[2 * i] = (byte)v;
            bytes[2 * i + 1] = (byte)(v >> 8);
        }

        return bytes;
    }

    /// <summary>Stored audio (headroom-scaled, as the recorders keep it) of <paramref name="samples"/>.</summary>
    public static PcmBuffer Stored(float[] samples)
    {
        var pcm = new short[samples.Length];
        for (var i = 0; i < pcm.Length; i++) pcm[i] = (short)(samples[i] / AudioFormat.StorageHeadroom * short.MaxValue);
        return PcmBuffer.From(pcm);
    }

    public static float[] Then(this float[] first, params float[][] rest) => [.. first, .. rest.SelectMany(r => r)];
}

/// <summary>Keeps every recording it is given.</summary>
sealed class RecordingSink : IRecordingSink
{
    public List<RawRecording> Recordings { get; } = [];

    public void Add(RawRecording recording) => Recordings.Add(recording);
}
