namespace VSCSExtension.Core.Audio.Messages;

/// <summary>The microphone was muted or unmuted, or the tones or all the audio moved on or off the speaker.</summary>
public sealed record AudioOptionsChanged(AudioOptions Options);

/// <summary>
/// The audio devices changed: one was plugged in or out, or chosen, or AFV connected or disconnected (which locks or
/// unlocks some of them).
/// </summary>
public sealed record AudioDevicesChanged(AudioDevices Devices);

/// <summary>The microphone's peak level, 0 to 1 (1 is clipping), for the UIs that started the meter.</summary>
/// <param name="Clients">The UIs to send it to.</param>
/// <param name="Level">The level.</param>
public sealed record InputLevelMeasured(IReadOnlyCollection<string> Clients, double Level);

/// <summary>The media effects' settings changed. A copy: changing it changes nothing.</summary>
public sealed record EffectsSettingsChanged(EffectsSettings Settings);
