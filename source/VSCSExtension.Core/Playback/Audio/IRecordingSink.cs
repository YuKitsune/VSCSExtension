namespace VSCSExtension.Core.Playback.Audio;

/// <summary>
/// Where a recorder sends what it has recorded: a <see cref="ClipFinalizer"/>, which stores it as a call, or a
/// <see cref="CoordConversation"/>, which joins a line call's utterances into one call.
/// </summary>
public interface IRecordingSink
{
    /// <summary>Takes a finished recording. Its audio belongs to the sink from now on.</summary>
    void Add(RawRecording recording);
}

/// <summary>Throws recordings away, wiping their audio.</summary>
public sealed class DiscardingSink : IRecordingSink
{
    public static readonly DiscardingSink Instance = new();

    public void Add(RawRecording recording) => Array.Clear(recording.Pcm, 0, recording.Length);
}
