namespace VSCSExtension.Core.Playback.Messages;

/// <summary>A recording has started playing, or carried on after a pause. Followed by <see cref="ReplayEnded"/>.</summary>
public sealed record ReplayStarted;

/// <summary>The recording playing has stopped, ended or been paused.</summary>
public sealed record ReplayEnded;
