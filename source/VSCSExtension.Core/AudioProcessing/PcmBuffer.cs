namespace VSCSExtension.Core.AudioProcessing;

/// <summary>
/// Recorded 48 kHz 16-bit mono audio, held in chunks of <see cref="ChunkSize"/> samples rather than one array. The
/// chunks are small enough to stay out of .NET's large-object heap (which is only freed by a full collection, which
/// pauses the audio threads too), are reused rather than allocated anew, and never need copying as a recording grows.
/// </summary>
/// <remarks>
/// Not thread-safe: one thread at a time, as a recording is handed from the recorder to the finalizer. Its audio is
/// cleared before a chunk is reused.
/// </remarks>
public sealed class PcmBuffer
{
    /// <summary>About 0.68 s; 64 KB, under the large-object heap's 85 KB.</summary>
    public const int ChunkSize = 1 << Shift;

    const int Shift = 15;
    const int Mask = ChunkSize - 1;

    // Chunks to reuse, cleared: enough for about half a minute of recording at once without allocating
    const int MaxPooled = 48;
    static readonly Stack<short[]> Pool = new Stack<short[]>();

    readonly List<short[]> chunks = new List<short[]>();

    /// <summary>How many samples it holds.</summary>
    public int Length { get; private set; }

    /// <summary>Sample <paramref name="index"/>, which must be less than <see cref="Length"/>.</summary>
    public short this[int index]
    {
        get => chunks[index >> Shift][index & Mask];
        set => chunks[index >> Shift][index & Mask] = value;
    }

    /// <summary>A buffer holding a copy of <paramref name="samples"/>.</summary>
    public static PcmBuffer From(short[] samples)
    {
        var buffer = new PcmBuffer();
        buffer.Add(samples, 0, samples.Length);
        return buffer;
    }

    /// <summary>Adds one sample to the end.</summary>
    public void Add(short sample)
    {
        if ((Length & Mask) == 0 && Length >> Shift == chunks.Count)
        {
            chunks.Add(Rent());
        }

        chunks[Length >> Shift][Length & Mask] = sample;
        Length++;
    }

    /// <summary>Adds <paramref name="count"/> samples to the end.</summary>
    public void Add(short[] samples, int offset, int count)
    {
        while (count > 0)
        {
            if ((Length & Mask) == 0 && Length >> Shift == chunks.Count)
            {
                chunks.Add(Rent());
            }

            int n = Math.Min(count, ChunkSize - (Length & Mask));
            Array.Copy(samples, offset, chunks[Length >> Shift], Length & Mask, n);
            Length += n;
            offset += n;
            count -= n;
        }
    }

    /// <summary>Adds <paramref name="count"/> samples of silence to the end.</summary>
    public void AddSilence(int count)
    {
        // Chunks come cleared
        while (count > 0)
        {
            if ((Length & Mask) == 0 && Length >> Shift == chunks.Count)
            {
                chunks.Add(Rent());
            }

            int n = Math.Min(count, ChunkSize - (Length & Mask));
            Length += n;
            count -= n;
        }
    }

    /// <summary>Cuts it down to its first <paramref name="length"/> samples, clearing the rest.</summary>
    public void Truncate(int length)
    {
        if (length >= Length)
        {
            return;
        }

        int keep = length == 0 ? 0 : ((length - 1) >> Shift) + 1;
        if (keep > 0)
        {
            Array.Clear(chunks[keep - 1], length - ((keep - 1) << Shift), ChunkSize - (length - ((keep - 1) << Shift)));
        }

        for (int i = chunks.Count - 1; i >= keep; i--)
        {
            Return(chunks[i], Math.Min(ChunkSize, Length - (i << Shift)));
            chunks.RemoveAt(i);
        }
        Length = length;
    }

    /// <summary>Clears the audio and empties it.</summary>
    public void Clear() => Truncate(0);

    static short[] Rent()
    {
        lock (Pool)
        {
            if (Pool.Count > 0)
            {
                return Pool.Pop();
            }
        }
        return new short[ChunkSize];
    }

    static void Return(short[] chunk, int used)
    {
        Array.Clear(chunk, 0, used);
        lock (Pool)
        {
            if (Pool.Count < MaxPooled)
            {
                Pool.Push(chunk);
            }
        }
    }
}
