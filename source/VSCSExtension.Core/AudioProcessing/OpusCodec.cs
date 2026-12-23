using System;
using System.Collections.Generic;
using Concentus.Enums;
using Concentus.Structs;

namespace VSCSExtension.Core.AudioProcessing;

/// <summary>
/// Compresses clips in memory with the Opus codec Concentus 1.1.7 (pure C#, merged into the extension by ILRepack).
/// Clips are recorded at 8 kHz (radio/telephone bandwidth, which is all AFV voice carries in
/// practice): audio is filtered and taken down from 48 kHz before encoding, and brought back up
/// to 48 kHz as it plays (<see cref="OpusReader"/>). About 1.5 KB per second, so 10 minutes is under 1 MB.
/// </summary>
public static class OpusCodec
{
    public const int StoredRate = 8000;
    internal const int Factor = AudioFormat.SampleRate / StoredRate;     // 6
    internal const int StoredFrame = StoredRate / 50;                    // 20 ms = 160 samples
    const int Bitrate = 12000;
    public const int MaxPacket = 1275;

    // Low-pass at 3.6 kHz (48 kHz design) for the rate change both ways: Blackman-windowed sinc.
    const int Taps = 121;
    static readonly float[] Lowpass = MakeLowpass(3600.0 / AudioFormat.SampleRate, Taps);

    static float[] MakeLowpass(double cutoff, int taps)
    {
        var h = new float[taps];
        int mid = taps / 2;
        double sum = 0;
        for (int i = 0; i < taps; i++)
        {
            int n = i - mid;
            double sinc = n == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * n) / (Math.PI * n);
            double w = 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / (taps - 1)) + 0.08 * Math.Cos(4 * Math.PI * i / (taps - 1));
            h[i] = (float)(sinc * w);
            sum += h[i];
        }
        for (int i = 0; i < taps; i++)
        {
            h[i] = (float)(h[i] / sum);
        }

        return h;
    }

    /// <summary>Sample <paramref name="k"/> of the 48 kHz audio taken down to 8 kHz, filtered, no delay.</summary>
    static short Downsample(PcmBuffer pcm, int k)
    {
        int center = k * Factor;
        double acc = 0;
        for (int j = 0; j < Taps; j++)
        {
            int idx = center + Taps / 2 - j;
            if (idx >= 0 && idx < pcm.Length)
            {
                acc += Lowpass[j] * pcm[idx];
            }
        }
        return (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(acc)));
    }

    /// <summary>
    /// One sample of the 8 kHz audio brought back up to 48 kHz, filtered, no delay: sample <paramref name="n"/> at 48 kHz,
    /// from the 8 kHz samples <paramref name="lowStart"/> on, which must include those from <see cref="FirstNeeded"/> to
    /// <see cref="LastNeeded"/> that there are.
    /// </summary>
    internal static float Upsample(float[] low, int lowStart, int lowCount, int n)
    {
        double acc = 0;
        int end = lowStart + lowCount;
        // Only every 6th input position is non-zero after zero-stuffing.
        for (int k = Math.Max(FirstNeeded(n), lowStart); k < end; k++)
        {
            int j = n + Taps / 2 - k * Factor;
            if (j < 0)
            {
                break;
            }

            if (j < Taps)
            {
                acc += Lowpass[j] * low[k - lowStart];
            }
        }
        return (float)(acc * Factor);
    }

    /// <summary>The first 8 kHz sample that sample <paramref name="n"/> at 48 kHz is made from.</summary>
    internal static int FirstNeeded(int n)
    {
        int first = n + Taps / 2 - (Taps - 1);
        return first <= 0 ? 0 : (first + Factor - 1) / Factor;
    }

    /// <summary>The last 8 kHz sample that sample <paramref name="n"/> at 48 kHz is made from.</summary>
    internal static int LastNeeded(int n) => (n + Taps / 2) / Factor;

    /// <summary>Compresses 48 kHz 16-bit mono audio, a 20 ms frame at a time.</summary>
    public static List<byte[]> Encode(PcmBuffer pcm)
    {
        int lowCount = (pcm.Length + Factor - 1) / Factor;
        var encoder = OpusEncoder.Create(StoredRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
        encoder.Bitrate = Bitrate;
        encoder.SignalType = OpusSignal.OPUS_SIGNAL_VOICE;

        var frames = new List<byte[]>(lowCount / StoredFrame + 1);
        var frame = new short[StoredFrame];
        var packet = new byte[MaxPacket];
        for (int pos = 0; pos < lowCount; pos += StoredFrame)
        {
            int n = Math.Min(StoredFrame, lowCount - pos);
            for (int i = 0; i < n; i++)
            {
                frame[i] = Downsample(pcm, pos + i);
            }

            if (n < frame.Length)
            {
                Array.Clear(frame, n, frame.Length - n);
            }

            int len = encoder.Encode(frame, 0, StoredFrame, packet, 0, MaxPacket);
            var copy = new byte[len];
            Buffer.BlockCopy(packet, 0, copy, 0, len);
            frames.Add(copy);
        }
        Array.Clear(frame, 0, frame.Length);
        Array.Clear(packet, 0, packet.Length);
        return frames;
    }
}
