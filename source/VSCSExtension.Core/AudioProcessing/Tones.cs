using System;
using System.Collections.Generic;

namespace VSCSExtension.Core.AudioProcessing;

/// <summary>Tones made in memory.</summary>
public static class Tones
{
    /// <summary>
    /// Tones one after the other, <paramref name="gapMs"/> apart, each <paramref name="toneMs"/> long with soft second
    /// and third harmonics and short fades: mono float samples.
    /// </summary>
    public static float[] Sequence(IReadOnlyList<int> frequencies, int toneMs, int gapMs, int sampleRate)
    {
        int toneSamples = sampleRate * toneMs / 1000;
        int gapSamples = sampleRate * gapMs / 1000;
        var mono = new float[frequencies.Count * toneSamples + (frequencies.Count - 1) * gapSamples];
        int frame = 0;
        for (int t = 0; t < frequencies.Count; t++)
        {
            for (int i = 0; i < toneSamples; i++, frame++)
            {
                double envelope = Math.Min(1.0, Math.Min(i / 40.0, (toneSamples - i) / 40.0));
                double phase = 2.0 * Math.PI * frequencies[t] * i / sampleRate;
                double sample = (Math.Sin(phase) + 0.25 * Math.Sin(2 * phase) + 0.10 * Math.Sin(3 * phase)) * envelope;
                mono[frame] = (float)(sample * 14000 / 32768.0);
            }
            if (t < frequencies.Count - 1)
            {
                frame += gapSamples; // silence
            }
        }
        return mono;
    }

    /// <summary>
    /// The same sample on every channel, at <paramref name="volume"/>, kept in range so that a 16-bit WAV never wraps.
    /// </summary>
    public static float[] Interleave(float[] mono, int channels, float volume)
    {
        var data = new float[mono.Length * channels];
        for (int i = 0; i < mono.Length; i++)
        {
            float v = Math.Max(-1f, Math.Min(1f, mono[i] * volume));
            for (int c = 0; c < channels; c++)
            {
                data[i * channels + c] = v;
            }
        }
        return data;
    }
}
