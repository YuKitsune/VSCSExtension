namespace VSCSExtension.Core.Playback.Messages;

/// <summary>
/// A new transmission has started on a frequency the controller listens to. Followed by an
/// <see cref="IncomingTransmissionEnded"/> on the frequency, but a very long transmission is cut in two, and its second
/// part starts again without ending first. Published on the audio thread.
/// </summary>
public sealed record IncomingTransmissionStarted(uint FrequencyHz);

/// <summary>
/// The transmission on a frequency has ended, after the short hangover that keeps a pause from cutting it in two. Published
/// on the audio thread, or the hooks' when the receiver goes.
/// </summary>
public sealed record IncomingTransmissionEnded(uint FrequencyHz);

/// <summary>Someone, the controller included, has started speaking on a line. Published on vatSys's Mumble thread.</summary>
public sealed record LineSpeechStarted(string Callsign);

/// <summary>
/// Line audio has started arriving: vatSys streams an open line all the time, silence included. Followed by
/// <see cref="LineAudioEnded"/>.
/// </summary>
public sealed record LineAudioStarted;

/// <summary>No line audio has arrived for a moment: every line is closed.</summary>
public sealed record LineAudioEnded;

/// <summary>A recording has started playing, or carried on after a pause. Followed by <see cref="ReplayEnded"/>.</summary>
public sealed record ReplayStarted;

/// <summary>The recording playing has stopped, ended or been paused.</summary>
public sealed record ReplayEnded;
