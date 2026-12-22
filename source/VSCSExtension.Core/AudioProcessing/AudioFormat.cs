namespace VSCSExtension.Core.AudioProcessing;

/// <summary>The format audio is recorded and kept in: mono, 48 kHz, 16-bit.</summary>
public static class AudioFormat
{
    public const int SampleRate = 48000;
    public const int OpusFrameSize = 960; // 20 ms

    /// <summary>Stored audio is scaled down by this much so loud AFV audio doesn't clip in 16-bit.</summary>
    public const float StorageHeadroom = 8f;
}
