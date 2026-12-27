using System.Collections;
using System.Reflection;
using vatsys;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Audio.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's volumes and audio devices, set as vatSys's own audio settings window sets them. vatSys saves the volumes
/// when it exits, and the devices when they are chosen.
/// </summary>
/// <remarks>
/// The volumes on the frequencies and the coordination lines are public. The tones' and alerts' volumes and the devices
/// are not (nor are their types), so they are found by reflection; if a vatSys update changes them, those settings say
/// they are not available. Use through <see cref="VatSysThread"/>. Publishes <see cref="AudioOptionsChanged"/> and
/// <see cref="AudioDevicesChanged"/> as they change in vatSys.
/// </remarks>
sealed class VatSysAudioSettings(IMessageBus bus, ILogger<VatSysAudioSettings> logger)
    : IAudioSettings, IStartable, IDisposable
{
    const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly FieldInfo? AudioInstance =
        typeof(Audio).GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    // The coordination lines' audio (vatSys's Mumble class), whose static Volume is public on a type that is not
    static readonly PropertyInfo? CoordinationVolume = typeof(Audio).Assembly.GetType("vatsys.Mumble")
        ?.GetProperty("Volume", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    static readonly PropertyInfo? TonesEngine = typeof(Audio).GetProperty("VSCSSoundsEngine", AnyInstance);
    static readonly PropertyInfo? AlertsEngine = typeof(Audio).GetProperty("AlertSoundsEngine", AnyInstance);
    static readonly MethodInfo? GetInputDevices = typeof(Audio).GetMethod("GetInputDevices", AnyInstance, null, [], null);
    static readonly MethodInfo? GetOutputDevices = typeof(Audio).GetMethod("GetOutputDevices", AnyInstance, null, [], null);
    static readonly MethodInfo? SetInputDevice = FindSetter("SetInputDevice");
    static readonly MethodInfo? SetOutputDevice = FindSetter("SetOutputDevice");
    static readonly PropertyInfo? InputDevice = typeof(Audio).GetProperty("InputDevice", AnyInstance);
    static readonly PropertyInfo? OutputDevice = typeof(Audio).GetProperty("OutputDevice", AnyInstance);

    // Additional devices (speakers among them), as in vatSys's audio settings window, which has room for four
    const int MaxDevicePairs = 4;
    static readonly PropertyInfo? AdditionalDevices = typeof(Audio).GetProperty("AdditionalDevices", AnyInstance);
    static readonly MethodInfo? SetAdditionalDevicePair = typeof(Audio).GetMethods(AnyInstance)
        .FirstOrDefault(m => m.Name == "SetAdditionalDevicePair" && m.GetParameters().Length == 3);
    static readonly MethodInfo? RemoveAdditionalDevicePair = typeof(Audio).GetMethods(AnyInstance)
        .FirstOrDefault(m => m.Name == "RemoveAdditionalDevicePair" && m.GetParameters().Length == 1);

    // Realistic HF: AFV's HF squelch, off
    static readonly PropertyInfo? UseHfSquelch =
        typeof(AFV).GetProperty("UseHfSquelch", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    static readonly MethodInfo? SetUseHfSquelch = typeof(Audio).GetMethods(AnyInstance)
        .FirstOrDefault(m => m.Name == "SetUseHFSquelch" && m.GetParameters().Length == 1);

    // vatSys's sliders: the frequencies and the microphone in dB, -18 to +18 in quarters; the coordination lines from 0
    // to 2; the tones and alerts from 0 to 1.5
    const double MaxGainDb = 18;
    const double MaxCoordination = 2;
    const double MaxTones = 1.5;

    // The microphone's level: AFV's public InputVolumeStream, whose arguments are GeoVR's (not referenced here, and not
    // EventArgs), so the handler takes object and reads their PeakVU (0 to 1, as vatSys's meter shows) by reflection
    static readonly EventInfo? InputVolumeStream =
        typeof(AFV).GetEvent("InputVolumeStream", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    readonly object _levelLock = new();
    bool _started; // on vatSys's UI thread

    // On vatSys's UI thread: all audio on the speaker before the first change, to put back on stop
    bool? _originalAllToSpeaker;
    Action<double>? _inputLevel;
    Delegate? _streamHandler;
    PropertyInfo? _peakVu;

    public event Action<double>? InputLevel
    {
        add
        {
            lock (_levelLock)
            {
                if (_streamHandler is null)
                {
                    var type = InputVolumeStream?.EventHandlerType
                               ?? throw new InvalidOperationException(
                                   "This version of vatSys does not let the VSCS show the microphone's level");
                    var method = typeof(VatSysAudioSettings).GetMethod(nameof(OnInputVolumeStream), AnyInstance)!;
                    var handler = Delegate.CreateDelegate(type, this, method);
                    InputVolumeStream.AddEventHandler(null, handler);
                    _streamHandler = handler;
                }

                _inputLevel += value;
            }
        }
        remove
        {
            lock (_levelLock)
            {
                _inputLevel -= value;
                if (_inputLevel is not null || _streamHandler is null)
                {
                    return;
                }

                InputVolumeStream?.RemoveEventHandler(null, _streamHandler);
                _streamHandler = null;
            }
        }
    }

    void OnInputVolumeStream(object? sender, object e)
    {
        _peakVu ??= e.GetType().GetProperty("PeakVU");
        if (_peakVu?.GetValue(e) is float level)
        {
            _inputLevel?.Invoke(level);
        }
    }

    /// <summary>
    /// Starts publishing the keys and devices as they change in vatSys. Call on vatSys's UI thread.
    /// </summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        // vatSys raises an event for Mute Input only (its setup page's key, or its mute toggle key). Speaker Tones
        // changes only on its VSCS setup page, which ours replaces.
        Audio.MuteInputChanged += OnKeysChanged;
        // A device plugged in or out, or chosen in vatSys's audio settings; and connecting to AFV or disconnecting,
        // which locks or unlocks the speaker and realistic HF
        Audio.DevicesChanged += OnDevicesChanged;
        AFV.Connected += OnDevicesChanged;
        AFV.Disconnected += OnDevicesChanged;
    }

    /// <summary>Stops publishing. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        if (_originalAllToSpeaker is { } original)
        {
            try
            {
                Audio.VSCSAllToSpeaker = original;
                _originalAllToSpeaker = null;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Cannot put all audio on the speaker back as it was");
            }
        }

        Audio.MuteInputChanged -= OnKeysChanged;
        Audio.DevicesChanged -= OnDevicesChanged;
        AFV.Connected -= OnDevicesChanged;
        AFV.Disconnected -= OnDevicesChanged;
    }

    public void Dispose() => VatSysThread.Run(Stop);

    // vatSys's events: vatSys must never see an exception
    void OnKeysChanged(object? sender, EventArgs e)
    {
        try
        {
            bus.Publish(new AudioOptionsChanged(GetOptions()));
        }
        catch (Exception ex)
        {
            logger.LogWarning("audio keys refresh failed: {Error}", ex.GetType().Name);
        }
    }

    async void OnDevicesChanged(object? sender, EventArgs e)
    {
        try
        {
            bus.Publish(new AudioDevicesChanged(await GetDevices(CancellationToken.None)));
        }
        catch (Exception ex)
        {
            // The UIs keep the devices they have; they ask again on opening the settings
            logger.LogWarning("audio devices refresh failed: {Error}", ex.GetType().Name);
        }
    }

    public Task<AudioVolumes> GetVolumes(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(ReadVolumes);
    }

    public Task<AudioVolumes> SetVolume(VolumeKind kind, double level, CancellationToken cancellationToken)
    {
        level = Clamp(level);
        return VatSysThread.Run(() =>
        {
            switch (kind)
            {
                case VolumeKind.Radio:
                    AFV.OuputVolume = ToGain(level);
                    break;
                case VolumeKind.Microphone:
                    AFV.InputVolume = ToGain(level);
                    break;
                case VolumeKind.Coordination:
                    SetCoordinationVolume((float)(level * MaxCoordination));
                    break;
                case VolumeKind.Tones:
                    SetEngineVolume(TonesEngine, (float)(level * MaxTones));
                    break;
                case VolumeKind.Alerts:
                    SetEngineVolume(AlertsEngine, (float)(level * MaxTones));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
            }

            return ReadVolumes();
        });
    }

    public Task<AudioDevices> GetDevices(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(ReadDevices);
    }

    public Task<AudioDevices> SetDevice(AudioDeviceKind kind, string id, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var audio = GetAudio();
            if (kind == AudioDeviceKind.Speaker)
            {
                SetSpeaker(audio, id);
                return ReadDevices();
            }

            var list = kind == AudioDeviceKind.Input ? GetInputDevices : GetOutputDevices;
            var set = kind == AudioDeviceKind.Input ? SetInputDevice : SetOutputDevice;
            if (list is null || set is null)
            {
                throw new InvalidOperationException("This version of vatSys does not let the VSCS choose audio devices");
            }

            var device = Devices(list, audio).FirstOrDefault(d => IdOf(d) == id)
                         ?? throw new InvalidOperationException("That audio device is no longer connected");
            try
            {
                set.Invoke(audio, [device]);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw new InvalidOperationException($"Cannot use {NameOf(device)}: {ex.InnerException.Message}");
            }

            return ReadDevices();
        });
    }

    public Task<AudioDevices> SetRealisticHf(bool value, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            if (UseHfSquelch is null || SetUseHfSquelch is null)
            {
                throw new InvalidOperationException("This version of vatSys does not let the VSCS change realistic HF");
            }

            if (AFV.IsConnected)
            {
                throw new InvalidOperationException("Disconnect from the voice server to change realistic HF");
            }

            // As vatSys's toggle: realistic HF is HF without its squelch
            Call(SetUseHfSquelch, GetAudio(), !value);
            return ReadDevices();
        });
    }

    // Mute Input, Speaker Tones and All to Speaker are the keys of vatSys's VSCS setup page. Their getters only read a
    // field of vatSys's audio, so they can be read on any thread; before vatSys's audio exists, all read as off.
    public AudioOptions GetOptions()
    {
        try
        {
            return new AudioOptions(Audio.MuteInput, Audio.VSCSTonesToSpeaker, Audio.VSCSAllToSpeaker);
        }
        catch (NullReferenceException)
        {
            return new AudioOptions(false, false);
        }
    }

    public Task<AudioOptions> SetMuteInput(bool value, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            Audio.MuteInput = value;
            return GetOptions();
        });
    }

    public Task<AudioOptions> SetSpeakerTones(bool value, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            Audio.VSCSTonesToSpeaker = value;
            return GetOptions();
        });
    }

    // vatSys's All to Speaker unmutes the speaker for the frequencies (AFV) and the lines (Mumble), and plays the tones
    // there too
    public Task<AudioOptions> SendAllAudioToSpeaker(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => SetAllToSpeaker(true));
    }

    public Task<AudioOptions> StopSendingAllAudioToSpeaker(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => SetAllToSpeaker(false));
    }

    // Call on vatSys's UI thread
    AudioOptions SetAllToSpeaker(bool isOnSpeaker)
    {
        _originalAllToSpeaker ??= Audio.VSCSAllToSpeaker;
        Audio.VSCSAllToSpeaker = isOnSpeaker;
        return GetOptions();
    }

    // The speaker is one of vatSys's additional device pairs: an output only, marked as a speaker. As vatSys's audio
    // settings window, pairs are only added or removed while not connected to AFV, and a new one is made empty first.
    static void SetSpeaker(Audio audio, string id)
    {
        if (AdditionalDevices is null || SetAdditionalDevicePair is null || RemoveAdditionalDevicePair is null)
        {
            throw new InvalidOperationException("This version of vatSys does not let the VSCS choose a speaker");
        }

        var speaker = Pairs(audio).FirstOrDefault(IsSpeaker);
        if (id == "")
        {
            if (speaker is null)
            {
                return;
            }

            EnsureUnlocked();
            Call(RemoveAdditionalDevicePair, audio, PairId(speaker));
            return;
        }

        var device = Devices(GetOutputDevices, audio).FirstOrDefault(d => IdOf(d) == id)
                     ?? throw new InvalidOperationException("That audio device is no longer connected");
        if (speaker is null)
        {
            EnsureUnlocked();
            var used = Pairs(audio).Select(PairId).ToList();
            var free = Enumerable.Range(0, MaxDevicePairs).Where(i => !used.Contains(i)).Cast<int?>().FirstOrDefault()
                       ?? throw new InvalidOperationException(
                           "vatSys has no room for another audio device. Remove one in its audio settings.");
            Call(SetAdditionalDevicePair, audio, free, null, null);
            speaker = Pairs(audio).First(p => PairId(p) == free);
        }

        Call(SetAdditionalDevicePair, audio, PairId(speaker), PairProperty(speaker, "Input"), device);
        speaker.GetType().GetProperty("Speaker", AnyInstance)!.SetValue(speaker, true);
    }

    static void EnsureUnlocked()
    {
        if (AFV.IsConnected)
        {
            throw new InvalidOperationException("Disconnect from the voice server to add or remove a speaker");
        }
    }

    // vatSys's AudioDevicePairs, with their Id, Input, Output and Speaker
    static List<object> Pairs(Audio audio)
    {
        return AdditionalDevices?.GetValue(audio) is IEnumerable pairs ? pairs.Cast<object>().ToList() : [];
    }

    static object? PairProperty(object pair, string name) => pair.GetType().GetProperty(name, AnyInstance)?.GetValue(pair);

    static int PairId(object pair) => PairProperty(pair, "Id") is int id ? id : -1;

    static bool IsSpeaker(object pair) => PairProperty(pair, "Speaker") is true;

    // Invokes one of vatSys's methods, with its own exception
    static void Call(MethodInfo method, object target, params object?[] args)
    {
        try
        {
            method.Invoke(target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new InvalidOperationException(ex.InnerException.Message, ex.InnerException);
        }
    }

    static AudioVolumes ReadVolumes()
    {
        return new AudioVolumes(
            FromGain(AFV.OuputVolume),
            FromGain(AFV.InputVolume),
            Clamp(GetCoordinationVolume() / MaxCoordination),
            Clamp(GetEngineVolume(TonesEngine) / MaxTones),
            Clamp(GetEngineVolume(AlertsEngine) / MaxTones));
    }

    static AudioDevices ReadDevices()
    {
        var audio = GetAudio();
        var outputs = Devices(GetOutputDevices, audio).Select(ToInfo).ToList();
        var speaker = Pairs(audio).Where(IsSpeaker).Select(p => IdOf(PairProperty(p, "Output"))).FirstOrDefault();
        return new AudioDevices(
            Devices(GetInputDevices, audio).Select(ToInfo).ToList(),
            outputs,
            IdOf(InputDevice?.GetValue(audio)),
            IdOf(OutputDevice?.GetValue(audio)),
            outputs.Any(o => o.Id == speaker) ? speaker : null,
            UseHfSquelch?.GetValue(null) is false,
            AFV.IsConnected);
    }

    // vatSys's AudioDevices, with their public ID and Name fields
    static List<object> Devices(MethodInfo? list, Audio audio)
    {
        return list?.Invoke(audio, []) is IEnumerable devices
            ? devices.Cast<object>().Where(d => !string.IsNullOrEmpty(IdOf(d))).ToList()
            : [];
    }

    static AudioDeviceInfo ToInfo(object device) => new(IdOf(device)!, NameOf(device) ?? IdOf(device)!);

    static string? IdOf(object? device) => Field(device, "ID");

    static string? NameOf(object? device) => Field(device, "Name");

    static string? Field(object? target, string name)
    {
        return target?.GetType().GetField(name, AnyInstance)?.GetValue(target) as string;
    }

    static MethodInfo? FindSetter(string name)
    {
        return typeof(Audio).GetMethods(AnyInstance)
            .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 1);
    }

    // A volume level, 0 to 1, to dB in vatSys's quarter steps, and back
    static float ToGain(double level) => (float)(Math.Round((level * 2 - 1) * MaxGainDb * 4) / 4);

    static double FromGain(float gain) => Clamp((gain / MaxGainDb + 1) / 2);

    static double Clamp(double level) => Math.Max(0, Math.Min(1, level));

    static Audio GetAudio()
    {
        return AudioInstance?.GetValue(null) as Audio
               ?? throw new InvalidOperationException("vatSys's audio has not started");
    }

    static double GetCoordinationVolume()
    {
        return CoordinationVolume?.GetValue(null) is float level ? level : 0;
    }

    static void SetCoordinationVolume(float level)
    {
        if (CoordinationVolume is null)
        {
            throw new InvalidOperationException("This version of vatSys does not let the VSCS set this volume");
        }

        CoordinationVolume.SetValue(null, level);
    }

    // The tones' and alerts' AudioPlaybackEngine, and its public Volume
    static (object Engine, PropertyInfo Volume)? Engine(PropertyInfo? engine)
    {
        if (AudioInstance?.GetValue(null) is not Audio audio || engine?.GetValue(audio) is not { } value)
        {
            return null;
        }

        var volume = value.GetType().GetProperty("Volume", AnyInstance);
        return volume is null ? null : (value, volume);
    }

    static double GetEngineVolume(PropertyInfo? engine)
    {
        return Engine(engine) is var (value, volume) && volume.GetValue(value) is float level ? level : 0;
    }

    static void SetEngineVolume(PropertyInfo? engine, float level)
    {
        var (value, volume) = Engine(engine)
                              ?? throw new InvalidOperationException(
                                  "This version of vatSys does not let the VSCS set this volume");
        volume.SetValue(value, level);
    }
}
