namespace VSCSExtension.Core.Audio.Messages;

/// <summary>Mute Input or Speaker Tones changed.</summary>
public sealed record AudioKeysChanged(AudioKeys Keys);

/// <summary>
/// The audio devices changed: one was plugged in or out, or chosen, or AFV connected or disconnected (which locks or
/// unlocks some of them).
/// </summary>
public sealed record AudioDevicesChanged(AudioDevices Devices);

/// <summary>The microphone's peak level, 0 to 1 (1 is clipping), for the UIs that started the meter.</summary>
/// <param name="Clients">The UIs to show it.</param>
/// <param name="Level">The level.</param>
public sealed record InputLevelMeasured(IReadOnlyCollection<string> Clients, double Level);

/// <summary>The media effects' settings changed. A copy: changing it changes nothing.</summary>
public sealed record EffectsSettingsChanged(EffectsSettings Settings);
