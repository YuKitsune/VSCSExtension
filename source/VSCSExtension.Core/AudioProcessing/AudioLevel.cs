using System;

namespace VSCSExtension.Core.AudioProcessing;

/// <summary>How loud audio is, in real RMS (1 is a full-scale square wave), and gains in dB.</summary>
public static class AudioLevel
{
    /// <summary>
    /// Speech level of stored (headroom-scaled) audio, in real RMS: the louder half of its 10 ms
    /// blocks, so pauses, pre-roll and hangover don't drag it down.
    /// </summary>
    public static double Speech(PcmBuffer pcm)
    {
        const int block = 480;
        int blocks = pcm.Length / block;
        if (blocks == 0)
        {
            return 0;
        }

        var levels = new double[blocks];
        for (int b = 0; b < blocks; b++)
        {
            double sum = 0;
            for (int i = b * block; i < (b + 1) * block; i++) { double s = pcm[i] / 32768.0; sum += s * s; }
            levels[b] = sum / block;
        }
        Array.Sort(levels);
        double top = 0;
        int count = 0;
        for (int b = blocks / 2; b < blocks; b++) { top += levels[b]; count++; }
        return Math.Sqrt(top / Math.Max(1, count)) * AudioFormat.StorageHeadroom;
    }

    /// <summary>
    /// The RMS of all of <paramref name="pcm"/>, in the units it holds (not undoing the headroom). 0 if empty.
    /// </summary>
    public static double Rms(PcmBuffer pcm)
    {
        var length = pcm.Length;
        if (length == 0)
        {
            return 0;
        }

        double sum = 0;
        for (var i = 0; i < length; i++)
        {
            var s = pcm[i] / 32768.0;
            sum += s * s;
        }

        return Math.Sqrt(sum / length);
    }

    /// <summary>The RMS of the first <paramref name="count"/> of <paramref name="samples"/>. 0 if none.</summary>
    public static double Rms(short[] samples, int count)
    {
        if (count == 0)
        {
            return 0;
        }

        double sum = 0;
        for (var i = 0; i < count; i++)
        {
            var x = samples[i] / 32768.0;
            sum += x * x;
        }

        return Math.Sqrt(sum / count);
    }

    /// <summary>The gain that <paramref name="db"/> decibels is: 0 dB is 1, +6 dB about 2.</summary>
    public static double Gain(double db) => Math.Pow(10, db / 20.0);
}
