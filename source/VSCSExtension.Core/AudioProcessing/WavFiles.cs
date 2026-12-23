using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Utils;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace VSCSExtension.Core.AudioProcessing;

/// <summary>WAV files, read and written in memory.</summary>
public static class WavFiles
{
    /// <summary>How long the WAV in <paramref name="wav"/> plays for.</summary>
    public static TimeSpan Duration(Stream wav)
    {
        using var reader = new WaveFileReader(wav);
        return reader.TotalTime;
    }

    /// <summary>The WAV in <paramref name="wav"/> as mono float samples at <paramref name="sampleRate"/>.</summary>
    public static float[] ReadMono(Stream wav, int sampleRate)
    {
        using var reader = new WaveFileReader(wav);
        var samples = reader.ToSampleProvider();
        if (samples.WaveFormat.Channels == 2)
        {
            samples = samples.ToMono();
        }

        if (samples.WaveFormat.SampleRate != sampleRate)
        {
            samples = new WdlResamplingSampleProvider(samples, sampleRate);
        }

        return ReadAll(samples);
    }

    /// <summary>Interleaved float samples as a 16-bit WAV in memory, positioned at its start.</summary>
    public static MemoryStream Write(float[] samples, int sampleRate, short channels)
    {
        var stream = new MemoryStream();
        using (var writer = new WaveFileWriter(new IgnoreDisposeStream(stream), new WaveFormat(sampleRate, 16, channels)))
        {
            writer.WriteSamples(samples, 0, samples.Length);
        }

        stream.Position = 0;
        return stream;
    }

    static float[] ReadAll(ISampleProvider samples)
    {
        var all = new List<float>();
        var buffer = new float[samples.WaveFormat.SampleRate * samples.WaveFormat.Channels];
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0)
        {
            all.AddRange(new ArraySegment<float>(buffer, 0, read));
        }

        return all.ToArray();
    }
}
