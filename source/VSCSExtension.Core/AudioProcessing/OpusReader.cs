using Concentus.Structs;

namespace VSCSExtension.Core.AudioProcessing;

/// <summary>Audio stored as Opus frames (<see cref="OpusCodec.Encode"/>), which <see cref="OpusReader"/> decodes.</summary>
public interface IOpusFrames
{
    /// <summary>How long the audio was, in samples at 48 kHz.</summary>
    int SampleCount { get; }

    /// <summary>How many 20 ms Opus frames it is stored as.</summary>
    int FrameCount { get; }

    /// <summary>
    /// Copies frame <paramref name="index"/> into <paramref name="buffer"/>, and returns its length: negative if the
    /// audio has been wiped.
    /// </summary>
    int ReadFrame(int index, byte[] buffer);
}

/// <summary>
/// Decodes Opus frames to 48 kHz as they are read, a 20 ms frame at a time, so that long audio is never held decoded
/// whole. Ends early if the audio is wiped.
/// </summary>
sealed class OpusReader
{
    readonly IOpusFrames clip;
    readonly OpusDecoder decoder = OpusDecoder.Create(OpusCodec.StoredRate, 1);
    readonly byte[] packet = new byte[OpusCodec.MaxPacket];
    readonly float[] frame = new float[OpusCodec.StoredFrame];

    // The 8 kHz audio around the position: from lowStart, lowCount samples long
    float[] low = new float[4 * OpusCodec.StoredFrame];
    int lowStart;
    int lowCount;
    int nextFrame;

    public OpusReader(IOpusFrames clip)
    {
        this.clip = clip;
        Length = Math.Min(clip.SampleCount, clip.FrameCount * OpusCodec.StoredFrame * OpusCodec.Factor);
    }

    /// <summary>How long it is, in samples at 48 kHz. Shorter if it was wiped while it was read.</summary>
    public int Length { get; private set; }

    /// <summary>How far it has been read, in samples at 48 kHz.</summary>
    public int Position { get; private set; }

    /// <summary>Reads the next samples, and returns how many: fewer than <paramref name="count"/> at its end.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        int read = 0;
        while (read < count && Position < Length)
        {
            if (!DecodeThrough(OpusCodec.LastNeeded(Position)))
            {
                Length = Position;
                break;
            }

            buffer[offset + read++] = OpusCodec.Upsample(low, lowStart, lowCount, Position) * AudioFormat.StorageHeadroom;
            Position++;
        }
        return read;
    }

    /// <summary>Clears the audio it holds.</summary>
    public void Wipe()
    {
        Array.Clear(low, 0, low.Length);
        Array.Clear(frame, 0, frame.Length);
        Array.Clear(packet, 0, packet.Length);
        lowCount = 0;
        Length = Position;
    }

    // Decodes up to 8 kHz sample k, or to the end. False if the audio was wiped.
    bool DecodeThrough(int k)
    {
        while (lowStart + lowCount <= k && nextFrame < clip.FrameCount)
        {
            var length = clip.ReadFrame(nextFrame, packet);
            if (length < 0)
            {
                return false;
            }

            var decoded = decoder.Decode(packet, 0, length, frame, 0, OpusCodec.StoredFrame);
            Array.Clear(packet, 0, length);
            nextFrame++;
            Append(decoded);
        }
        return true;
    }

    void Append(int count)
    {
        if (lowCount + count > low.Length)
        {
            // What the position no longer needs makes room
            var drop = Math.Max(0, Math.Min(lowCount, OpusCodec.FirstNeeded(Position) - lowStart));
            Array.Copy(low, drop, low, 0, lowCount - drop);
            Array.Clear(low, lowCount - drop, drop);
            lowStart += drop;
            lowCount -= drop;
            if (lowCount + count > low.Length)
            {
                Array.Resize(ref low, Math.Max(low.Length * 2, lowCount + count));
            }
        }

        Array.Copy(frame, 0, low, lowCount, count);
        lowCount += count;
    }
}
