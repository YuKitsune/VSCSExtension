using System;
using NAudio.Wave;

namespace VSCSExtension.Core.AudioProcessing;

/// <summary>
/// Mains background noise: a faint 50 Hz mains hum for your own frequency transmissions, measured off the background of an
/// Airservices voice recording (FOI release): 50 Hz and its 2nd, 3rd, 5th, 9th and 10th harmonics, with
/// 250 Hz and 50 Hz dominant, all at their recorded balance. Raised 25.8 dB from the recording: -56.4 dBFS
/// RMS in all before AFV's mic gain, roughly 38 dB under speech.
/// Endless and phase-continuous, so it can sit in vatSys's mic mixer without clicks.
/// </summary>
public sealed class MainsNoise : ISampleProvider
{
    // (frequency Hz, RMS level dBFS, start phase).
    internal static readonly (double hz, double rmsDb, double phase)[] Partials =
    {
        (50, -61.1, 0.0),
        (100, -77.0, 0.7),
        (150, -73.4, 1.1),
        (250, -58.6, 2.3),
        (450, -76.3, 0.4),
        (500, -74.4, 1.9),
    };

    readonly double[] amp, step, phase;
    readonly int channels;

    public MainsNoise(int sampleRate, int channels)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        this.channels = Math.Max(1, channels);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, this.channels);
        amp = new double[Partials.Length];
        step = new double[Partials.Length];
        phase = new double[Partials.Length];
        for (int i = 0; i < Partials.Length; i++)
        {
            amp[i] = Math.Sqrt(2) * Math.Pow(10, Partials[i].rmsDb / 20);
            step[i] = 2 * Math.PI * Partials[i].hz / sampleRate;
            phase[i] = Partials[i].phase;
        }
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / channels;
        for (int f = 0; f < frames; f++)
        {
            double s = 0;
            for (int i = 0; i < amp.Length; i++)
            {
                s += amp[i] * Math.Sin(phase[i]);
                phase[i] += step[i];
                if (phase[i] > 2 * Math.PI)
                {
                    phase[i] -= 2 * Math.PI;
                }
            }
            for (int c = 0; c < channels; c++)
            {
                buffer[offset + f * channels + c] = (float)s;
            }
        }
        // A partial frame (never expected) is filled with silence so the mixer always gets count.
        for (int k = frames * channels; k < count; k++)
        {
            buffer[offset + k] = 0;
        }

        return count;
    }
}
