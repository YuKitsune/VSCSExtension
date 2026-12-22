using VSCSExtension.Core.Playback;

namespace VSCSExtension.Core.Playback.Messages;

/// <summary>A recording has started playing, or carried on after a pause. Followed by <see cref="ReplayEnded"/>.</summary>
public sealed record ReplayStarted;

/// <summary>The recording playing has stopped, ended or been paused.</summary>
public sealed record ReplayEnded;

/// <summary>Which replay key: the one for transmissions, or the one for line calls.</summary>
public enum ReplayKey { Transmission, LineCall }

/// <summary>
/// A replay keybind (Replay Last, Replay Coord) was pressed. It acts as the SAY AGAIN key does: it pauses or resumes the
/// replay, else plays the latest transmission (or line call from someone else).
/// </summary>
public sealed record ReplayKeyPressed(ReplayKey Key);

/// <summary>The replay keybinds were set in vatSys's Keyboard window: Playback keeps them with its settings.</summary>
/// <param name="Replay">Replay Last's binding, or empty for none.</param>
/// <param name="LineCallReplay">Replay Coord's binding, or empty for none.</param>
public sealed record ReplayKeybindsChanged(string Replay, string LineCallReplay);

/// <summary>What is replaying, and whether recording works. Published about five times a second, and on each change.</summary>
public sealed record ReplayStateChanged(PlaybackState State);

/// <summary>The recordings kept changed. Every one, newest first.</summary>
public sealed record RecordingsChanged(IReadOnlyList<Recording> Recordings);

/// <summary>Playback's settings changed. A copy: changing it changes nothing.</summary>
public sealed record PlaybackSettingsChanged(PlaybackSettings Settings);
