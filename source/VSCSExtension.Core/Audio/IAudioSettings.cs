namespace VSCSExtension.Core.Audio;

/// <summary>The volumes that can be set.</summary>
public enum VolumeKind
{
    /// <summary>The frequencies (Audio for Voice).</summary>
    Radio,

    /// <summary>The microphone, on the frequencies.</summary>
    Microphone,

    /// <summary>Calls on the coordination lines.</summary>
    Coordination,

    /// <summary>The VSCS's tones: ringing, call sounds.</summary>
    Tones,

    /// <summary>Alerts.</summary>
    Alerts
}

/// <summary>
/// Every volume, each as a level from 0 (lowest) to 1 (highest). The provider maps the levels to its own scales.
/// </summary>
public sealed record AudioVolumes(double Radio, double Microphone, double Coordination, double Tones, double Alerts);

/// <summary>Whether the microphone is muted, and where the VSCS's tones and the rest of its audio play.</summary>
/// <param name="MuteInput">The microphone is muted, on the frequencies and the lines.</param>
/// <param name="SpeakerTones">The VSCS's tones (ringing, call sounds) also play on the speaker.</param>
/// <param name="IsAllAudioOnSpeaker">
/// All the VSCS's audio (the frequencies, the lines and the tones) also plays on the speaker.
/// </param>
public sealed record AudioOptions(bool MuteInput, bool SpeakerTones, bool IsAllAudioOnSpeaker = false);

/// <summary>An audio device the controller can choose.</summary>
/// <param name="Id">The device's ID, to choose it by.</param>
/// <param name="Name">Its name, as Windows has it.</param>
public sealed record AudioDeviceInfo(string Id, string Name);

/// <summary>
/// The input and output devices to choose from, those chosen (null if none or not known), and how the radio sounds.
/// </summary>
/// <param name="Speaker">The output, if any, that is a speaker: an additional device the VSCS's sounds also play on.</param>
/// <param name="RealisticHf">HF frequencies sound as HF does, with its noise (no squelch).</param>
/// <param name="Locked">
/// While connected to the voice network, adding or removing a speaker, and changing <paramref name="RealisticHf"/>, are
/// refused (as in vatSys's own audio settings).
/// </param>
public sealed record AudioDevices(
    IReadOnlyList<AudioDeviceInfo> Inputs,
    IReadOnlyList<AudioDeviceInfo> Outputs,
    string? Input,
    string? Output,
    string? Speaker = null,
    bool RealisticHf = false,
    bool Locked = false);

/// <summary>Whether a device records (a microphone), plays (a headset), or also plays the VSCS's sounds (a speaker).</summary>
public enum AudioDeviceKind
{
    Input,
    Output,
    Speaker
}

/// <summary>
/// The audio settings: the volumes, the audio devices, and the <see cref="AudioOptions"/>. A provider publishes
/// <see cref="Messages.AudioOptionsChanged"/> and <see cref="Messages.AudioDevicesChanged"/> when they change outside
/// these settings (in the provider's own), and when devices are plugged in, or locked or unlocked.
/// </summary>
public interface IAudioSettings
{
    Task<AudioVolumes> GetVolumes(CancellationToken cancellationToken);

    /// <summary>Sets a volume, as a level from 0 to 1. Returns every volume as it now is.</summary>
    Task<AudioVolumes> SetVolume(VolumeKind kind, double level, CancellationToken cancellationToken);

    Task<AudioDevices> GetDevices(CancellationToken cancellationToken);

    /// <summary>
    /// Chooses a device by its ID; for the speaker, an empty ID means none. Returns the devices as they now are. Throws
    /// if it cannot be used.
    /// </summary>
    Task<AudioDevices> SetDevice(AudioDeviceKind kind, string id, CancellationToken cancellationToken);

    /// <summary>Turns realistic HF on or off. Returns the devices as they now are. Throws while locked.</summary>
    Task<AudioDevices> SetRealisticHf(bool value, CancellationToken cancellationToken);

    /// <summary>
    /// Mute Input, Speaker Tones and all audio on the speaker, as they are now. Can be called on any thread, and returns
    /// at once.
    /// </summary>
    AudioOptions GetOptions();

    /// <summary>Mutes the microphone, or unmutes it. Returns the options as they now are.</summary>
    Task<AudioOptions> SetMuteInput(bool value, CancellationToken cancellationToken);

    /// <summary>Plays the VSCS's tones on the speaker too, or not. Returns the options as they now are.</summary>
    Task<AudioOptions> SetSpeakerTones(bool value, CancellationToken cancellationToken);

    /// <summary>
    /// Plays all the VSCS's audio (the frequencies, the lines and the tones) on the speaker too. Returns the options as
    /// they now are.
    /// </summary>
    Task<AudioOptions> SendAllAudioToSpeaker(CancellationToken cancellationToken);

    /// <summary>
    /// Stops playing the VSCS's audio on the speaker, but for the tones while <see cref="AudioOptions.SpeakerTones"/>
    /// is on. Returns the options as they now are.
    /// </summary>
    Task<AudioOptions> StopSendingAllAudioToSpeaker(CancellationToken cancellationToken);

    /// <summary>
    /// The microphone's peak level, from 0 to 1 (1 is clipping), many times a second while it is open. Raised on any
    /// thread. Listen only while it is needed: the provider may only follow the level while there are listeners.
    /// </summary>
    event Action<double>? InputLevel;
}
