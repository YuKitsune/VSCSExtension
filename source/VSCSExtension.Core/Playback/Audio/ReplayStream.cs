using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Playback.Audio;

/// <summary>
/// One recording's audio as it plays: decoded, and sped up, a block at a time, so that however long it is, only a few
/// milliseconds of it are ever held decoded. Ends early if the recording is wiped.
/// </summary>
sealed class ReplayStream
{
    readonly Clip clip;
    readonly OpusReader decoder;
    readonly TimeStretch? stretch;

    /// <param name="clip">The recording.</param>
    /// <param name="speed">How much faster it plays, pitch unchanged: 1 or more.</param>
    public ReplayStream(Clip clip, double speed)
    {
        this.clip = clip;
        decoder = new OpusReader(clip);
        if (TimeStretch.Changes(speed, decoder.Length))
        {
            stretch = new TimeStretch(decoder.Read, decoder.Length, speed);
        }
    }

    /// <summary>How long it plays for, in samples at 48 kHz.</summary>
    public int Length => stretch?.Length ?? decoder.Length;

    /// <summary>How far it has played, in samples at 48 kHz.</summary>
    public int Position => stretch?.Position ?? decoder.Position;

    /// <summary>Reads the next samples, and returns how many: fewer than <paramref name="count"/> at its end.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        if (clip.IsWiped)
        {
            return 0;
        }

        return stretch?.Read(buffer, offset, count) ?? decoder.Read(buffer, offset, count);
    }

    /// <summary>Clears the audio it holds.</summary>
    public void Wipe()
    {
        decoder.Wipe();
        stretch?.Wipe();
    }
}
