namespace VSCSExtension.Core.AudioProcessing;

/// <summary>
/// Turns audio as vatSys gives it into the stored samples: 16-bit, scaled down by
/// <see cref="AudioFormat.StorageHeadroom"/> so that loud audio doesn't clip.
/// </summary>
public static class CaptureFormat
{
    /// <summary>
    /// AFV's mix (floats, which run well above ±1 before the output volume) as stored units, with headroom so that it
    /// doesn't clip. Returns how many samples it wrote.
    /// </summary>
    public static int FromMix(float[] mix, int offset, int count, short[] into)
    {
        for (var i = 0; i < count; i++)
        {
            var f = mix[offset + i] / AudioFormat.StorageHeadroom;
            if (f > 1f)
            {
                f = 1f;
            }
            else if (f < -1f)
            {
                f = -1f;
            }

            into[i] = (short)(f * short.MaxValue);
        }

        return count;
    }

    /// <summary>
    /// 16-bit little-endian PCM, scaled by <paramref name="scale"/> and kept in range. Returns how many samples it wrote.
    /// </summary>
    public static int FromPcm16(byte[] pcm16, int offset, int byteCount, short[] into, float scale = 1f)
    {
        var samples = byteCount / 2;
        for (var i = 0; i < samples; i++)
        {
            var v = (short)(pcm16[offset + 2 * i] | (pcm16[offset + 2 * i + 1] << 8));
            if (scale == 1f)
            {
                into[i] = v;
                continue;
            }

            var x = v * scale;
            into[i] = (short)(x > short.MaxValue ? short.MaxValue : x < short.MinValue ? short.MinValue : x);
        }

        return samples;
    }
}
