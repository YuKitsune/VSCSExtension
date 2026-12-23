using VSCSExtension.Core.Playback;

namespace VSCSExtension.Core.Playback.Messages;

/// <summary>A recording has started playing, or carried on after a pause. Followed by <see cref="ReplayEnded"/>.</summary>
public sealed record ReplayStarted;

/// <summary>The recording playing has stopped, ended or been paused.</summary>
public sealed record ReplayEnded;

/// <summary>What is replaying, and whether recording works. Published about five times a second, and on each change.</summary>
public sealed record ReplayStateChanged(PlaybackState State);

/// <summary>The recordings kept changed. Every one, newest first.</summary>
public sealed record RecordingsChanged(IReadOnlyList<Recording> Recordings);

/// <summary>Playback's settings changed. A copy: changing it changes nothing.</summary>
public sealed record PlaybackSettingsChanged(PlaybackSettings Settings);
