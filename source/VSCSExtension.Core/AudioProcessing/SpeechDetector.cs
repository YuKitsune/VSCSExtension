using System;

namespace VSCSExtension.Core.AudioProcessing;

/// <summary>
/// Finds speech in a stream of short blocks (10 ms, say) by its level: louder than <paramref name="absoluteRms"/>,
/// and <paramref name="floorRatio"/> times the noise floor. The noise floor follows quiet quickly and loud only very
/// slowly, so that speech doesn't raise it.
/// </summary>
/// <param name="absoluteRms">The real RMS below which nothing counts as speech, whatever the noise floor.</param>
/// <param name="floorRatio">How many times the noise floor speech must be (4 is about 12 dB).</param>
/// <remarks>Not thread-safe: give it the blocks in order, from one thread.</remarks>
public sealed class SpeechDetector(double absoluteRms, double floorRatio)
{
    double _floor = -1;

    /// <summary>Whether the first <paramref name="count"/> of <paramref name="block"/> are speech.</summary>
    public bool IsSpeech(short[] block, int count)
    {
        var rms = AudioLevel.Rms(block, count);

        if (_floor < 0)
        {
            _floor = rms;
        }
        else if (rms < _floor)
        {
            _floor += (rms - _floor) * 0.2;
        }
        else
        {
            _floor += (rms - _floor) * 0.002;
        }

        _floor = Math.Max(_floor, 1e-5);

        return rms > absoluteRms && rms > _floor * floorRatio;
    }
}
