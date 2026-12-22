namespace VSCSExtension.Core.Playback.Messages;

/// <summary>A new transmission has started on a frequency the controller listens to. Published on the audio thread.</summary>
public sealed record IncomingTransmissionStarted(uint FrequencyHz);

/// <summary>Someone, the controller included, has started speaking on a line. Published on vatSys's Mumble thread.</summary>
public sealed record LineSpeechStarted(string Callsign);
