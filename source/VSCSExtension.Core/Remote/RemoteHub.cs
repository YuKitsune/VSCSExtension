using System.Text.Json;
using System.Text.Json.Serialization;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Radar;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Session;

namespace VSCSExtension.Core.Remote;

/// <summary>
/// The protocol between the web UI and the extension, without the transport.
/// </summary>
/// <remarks>
/// <para>The UI sends:</para>
/// <list type="bullet">
/// <item><c>{"type":"invoke","id":"1","cmd":"...","args":{...}}</c>, answered with
/// <c>{"type":"response","id":"1","ok":true,"data":...}</c> or <c>{"type":"response","id":"1","ok":false,"error":"..."}</c>.</item>
/// <item><c>{"type":"ping"}</c>, answered with <c>{"type":"pong"}</c>.</item>
/// </list>
/// <para>The extension sends <c>{"type":"event","name":"...","payload":...}</c> to every UI when something changes.
/// See <see cref="Commands"/> and <see cref="Events"/> for the names.</para>
/// </remarks>
public sealed class RemoteHub : IDisposable
{
    public static class Commands
    {
        /// <summary>Returns a <see cref="StateSnapshot"/>.</summary>
        public const string GetState = "state_get";

        /// <summary>Args: <c>{provider, id}</c>.</summary>
        public const string Call = "coordination_call";

        /// <summary>Args: <c>{provider, id}</c>.</summary>
        public const string Answer = "coordination_answer";

        /// <summary>Args: <c>{provider, id}</c>.</summary>
        public const string HangUp = "coordination_hangup";

        /// <summary>Ends every call. No args.</summary>
        public const string HangUpAll = "coordination_hangup_all";

        /// <summary>Args: <c>{id, value}</c>.</summary>
        public const string SetReceive = "radio_set_rx";

        /// <summary>Args: <c>{id, value}</c>.</summary>
        public const string SetTransmit = "radio_set_tx";

        /// <summary>Returns the stations to offer when adding a frequency (<see cref="StationOption"/>s). No args.</summary>
        public const string StationOptions = "radio_station_options";

        /// <summary>Adds a station's frequencies. Args: <c>{name, group}</c>.</summary>
        public const string AddStation = "radio_add";

        /// <summary>
        /// Presses or releases push to talk for this UI. Args: <c>{value}</c>. The controller transmits while any UI holds
        /// it, and a UI that disconnects lets go.
        /// </summary>
        public const string PushToTalk = "radio_ptt";

        /// <summary>
        /// Holds a frequency's Tx key, or lets go of it, for this UI. Args: <c>{id, value}</c>. While held, the controller
        /// transmits on that frequency alone (<see cref="IRadioProvider.HoldTransmit"/>). One is held at a time, and a UI
        /// that disconnects lets go.
        /// </summary>
        public const string HoldTransmit = "radio_hold_tx";

        /// <summary>Removes a frequency. Args: <c>{id}</c>.</summary>
        public const string RemoveStation = "radio_remove";

        /// <summary>
        /// Zooms the vatSys window. Args: <c>{change}</c>, one of increase, decrease, or reset. Returns the new zoom.
        /// </summary>
        public const string WindowZoom = "window_zoom";

        /// <summary>Returns the zoom of the vatSys window, where 1 is the size of the vacs client. No args.</summary>
        public const string WindowGetZoom = "window_get_zoom";

        /// <summary>Makes the vatSys window full screen, or not. Args: <c>{value}</c>. Returns whether it is.</summary>
        public const string WindowSetFullscreen = "window_set_fullscreen";

        /// <summary>Returns whether the vatSys window is full screen. No args.</summary>
        public const string WindowGetFullscreen = "window_get_fullscreen";

        /// <summary>Shrinks the vatSys window to one key (mini mode), or not. Args: <c>{value}</c>. Returns whether it is.</summary>
        public const string WindowSetMini = "window_set_mini";

        /// <summary>Returns whether the vatSys window is in mini mode. No args.</summary>
        public const string WindowGetMini = "window_get_mini";

        /// <summary>Keeps the vatSys window above other windows, or not. Args: <c>{value}</c>. Returns whether it is.</summary>
        public const string WindowSetAlwaysOnTop = "window_set_always_on_top";

        /// <summary>Returns whether the vatSys window is kept above other windows. No args.</summary>
        public const string WindowGetAlwaysOnTop = "window_get_always_on_top";

        /// <summary>Returns a <see cref="RemoteAccessInfo"/>. No args.</summary>
        public const string RemoteAccessGet = "remote_access_get";

        /// <summary>Allows access from the network. Returns a <see cref="RemoteAccessInfo"/>. No args.</summary>
        public const string RemoteAccessEnable = "remote_access_enable";

        /// <summary>
        /// Stops access from other devices on the network, deletes the access key, and disconnects them. Returns the new
        /// state.
        /// </summary>
        public const string RemoteAccessDisable = "remote_access_disable";

        /// <summary>Forgets the call history.</summary>
        public const string ClearCallHistory = "calls_clear";

        /// <summary>Returns the <see cref="AudioVolumes"/>. No args.</summary>
        public const string AudioGetVolumes = "audio_get_volumes";

        /// <summary>
        /// Sets a volume. Args: kind (a <see cref="VolumeKind"/>), value (a slider's position, 0 to 1). Returns the
        /// <see cref="AudioVolumes"/>.
        /// </summary>
        public const string AudioSetVolume = "audio_set_volume";

        /// <summary>Returns the <see cref="AudioDevices"/>. No args.</summary>
        public const string AudioGetDevices = "audio_get_devices";

        /// <summary>
        /// Chooses an audio device. Args: kind (input, output or speaker), id (for the speaker, "" for none). Returns the
        /// <see cref="AudioDevices"/>.
        /// </summary>
        public const string AudioSetDevice = "audio_set_device";

        /// <summary>Turns realistic HF on or off. Args: value. Returns the <see cref="AudioDevices"/>.</summary>
        public const string AudioSetRealisticHf = "audio_set_realistic_hf";

        /// <summary>Mutes the microphone, or unmutes it. Args: value. Returns the <see cref="AudioKeys"/>.</summary>
        public const string AudioSetMuteInput = "audio_set_mute_input";

        /// <summary>Plays the VSCS's tones on the speaker too, or not. Args: value. Returns the <see cref="AudioKeys"/>.</summary>
        public const string AudioSetSpeakerTones = "audio_set_speaker_tones";

        /// <summary>
        /// Starts sending this UI the microphone's level (<see cref="Events.InputLevel"/>) until it stops it or goes.
        /// No args.
        /// </summary>
        public const string AudioMeterStart = "audio_meter_start";

        /// <summary>Stops sending this UI the microphone's level. No args.</summary>
        public const string AudioMeterStop = "audio_meter_stop";

        /// <summary>
        /// Applies and saves the media effects (Pause Media, Duck Discord). Args: <c>{settings}</c>, an
        /// <see cref="EffectsSettings"/>. Returns them as applied.
        /// </summary>
        public const string AudioSetEffects = "audio_set_effects";

        /// <summary>
        /// Plays a recording from the start, instead of any recording playing. Args: <c>{id, continuous}</c>; played
        /// continuously, it carries on into the next newer recording. Fails if the recording is no longer kept.
        /// </summary>
        public const string PlaybackPlay = "playback_play";

        /// <summary>Plays the newest transmission received, if there is one. No args.</summary>
        public const string PlaybackPlayLatest = "playback_play_latest";

        /// <summary>Holds the recording playing where it is. No args.</summary>
        public const string PlaybackPause = "playback_pause";

        /// <summary>Carries on with the paused recording. No args.</summary>
        public const string PlaybackResume = "playback_resume";

        /// <summary>Stops the replay. No args.</summary>
        public const string PlaybackStop = "playback_stop";

        /// <summary>PLAY BACK's DELETE ALL: stops any replay and deletes every recording kept. No args.</summary>
        public const string PlaybackDeleteAll = "playback_delete_all";

        /// <summary>
        /// Applies and saves the recording and replay settings. Args: <c>{settings}</c>, a <see cref="PlaybackSettings"/>.
        /// Returns them as applied.
        /// </summary>
        public const string PlaybackSetSettings = "playback_set_settings";

        /// <summary>The AFK key: AFK on or off. Args: <c>{value}</c>.</summary>
        public const string SetAfk = "afk_set";

        /// <summary>
        /// Applies and saves the alert settings. Args: <c>{settings}</c>, an <see cref="AlertSettings"/>. Returns them as
        /// applied.
        /// </summary>
        public const string AlertsSetSettings = "alerts_set_settings";
    }

    public static class Events
    {
        /// <summary>Payload: <see cref="SessionInfo"/>.</summary>
        public const string Session = "session";

        /// <summary>Payload: the <see cref="Radar.SelectedPilot"/>, or null.</summary>
        public const string SelectedPilot = "radar:selected_pilot";

        /// <summary>Payload: every <see cref="CoordinationLine"/>.</summary>
        public const string Lines = "coordination:lines";

        /// <summary>Payload: every <see cref="DirectAccessTab"/>, with its keys at their cells. Sent after <see cref="Lines"/>.</summary>
        public const string Tabs = "coordination:tabs";

        /// <summary>Payload: every <see cref="RadioStation"/>.</summary>
        public const string Stations = "radio:stations";

        /// <summary>Payload: true while transmitting.</summary>
        public const string Transmitting = "radio:transmitting";

        /// <summary>Payload: true while the vatSys window is full screen.</summary>
        public const string WindowFullscreen = "window:fullscreen";

        /// <summary>Payload: true while the vatSys window is in mini mode.</summary>
        public const string WindowMini = "window:mini";

        /// <summary>Whether the vatSys window is kept above other windows, when that changes.</summary>
        public const string WindowAlwaysOnTop = "window:always_on_top";

        /// <summary>The call history, newest first.</summary>
        public const string CallHistory = "calls:history";

        /// <summary>The microphone's peak level, 0 to 1 (1 is clipping), to the UIs that started the meter.</summary>
        public const string InputLevel = "audio:input_level";

        /// <summary>The <see cref="AudioVolumes"/>, after any UI changes one.</summary>
        public const string Volumes = "audio:volumes";

        /// <summary>The <see cref="AudioKeys"/>, after any UI presses one, or they change in vatSys.</summary>
        public const string Keys = "audio:keys";

        /// <summary>The <see cref="AudioDevices"/>, after any UI chooses one, or they change in vatSys.</summary>
        public const string Devices = "audio:devices";

        /// <summary>The <see cref="RemoteAccessInfo"/>, after access from other devices is turned on or off.</summary>
        public const string RemoteAccess = "remote_access";

        /// <summary>The <see cref="EffectsSettings"/>, after any UI changes them.</summary>
        public const string Effects = "audio:effects";

        /// <summary>Payload: <see cref="Core.Playback.PlaybackState"/>. Sent only when it changes.</summary>
        public const string PlaybackState = "playback:state";

        /// <summary>Payload: every <see cref="Recording"/> kept, newest first.</summary>
        public const string PlaybackRecordings = "playback:recordings";

        /// <summary>Payload: <see cref="Core.Playback.PlaybackSettings"/>.</summary>
        public const string PlaybackSettings = "playback:settings";

        /// <summary>Payload: <see cref="AfkState"/>.</summary>
        public const string Afk = "afk";

        /// <summary>Payload: <see cref="BlockedState"/>. Sent only when it changes.</summary>
        public const string Blocked = "alerts:blocked";

        /// <summary>Payload: <see cref="AlertSettings"/>.</summary>
        public const string AlertSettings = "alerts:settings";
    }

    /// <summary>Everything the UI shows. The UI asks for it when it connects, then follows the events.</summary>
    public sealed record StateSnapshot(
        SessionInfo Session,
        SelectedPilot? SelectedPilot,
        IReadOnlyList<CoordinationLine> Lines,
        IReadOnlyList<DirectAccessTab> Tabs,
        IReadOnlyList<RadioStation> Stations,
        bool Transmitting,
        AudioKeys AudioKeys,
        IReadOnlyList<CallRecord> Calls,
        LineColours? LineColours,
        PlaybackSnapshot Playback,
        AfkState Afk,
        AlertsSnapshot Alerts,
        EffectsSettings Effects);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    readonly CoordinationService _coordination;
    readonly IRadioProvider _radio;
    readonly ISessionProvider _session;
    readonly ISelectedPilotProvider _selectedPilot;
    readonly IDesktopWindow? _window;
    readonly IRemoteAccess? _remoteAccess;
    readonly ILineColourProvider? _lineColours;
    readonly IAudioSettings _audio;
    readonly InputLevelMeter _meter;
    readonly CallHistory _calls;
    readonly PlaybackService _playback;
    readonly AfkService _afk;
    readonly AlertService _alerts;
    readonly AudioEffects _effects;
    readonly IDisposable[] _subscriptions;

    // The last of each event sent regularly, so that it only goes out again when it has changed
    readonly Dictionary<string, string> _lastSent = new(StringComparer.Ordinal);

    // The UIs holding push to talk down. The controller transmits while any does.
    readonly HashSet<string> _pushToTalkHolders = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _pushToTalkLock = new(1, 1);

    // The UI holding a frequency's Tx key, and the frequency
    (string ClientId, string StationId)? _holder;
    readonly SemaphoreSlim _holdLock = new(1, 1);

    public RemoteHub(
        CoordinationService coordination,
        IRadioProvider radio,
        ISessionProvider session,
        ISelectedPilotProvider selectedPilot,
        IAudioSettings audio,
        PlaybackService playback,
        AfkService afk,
        AlertService alerts,
        AudioEffects effects,
        IMessageBus bus,
        TimeProvider time,
        IDesktopWindow? window = null,
        IRemoteAccess? remoteAccess = null,
        ILineColourProvider? lineColours = null)
    {
        _coordination = coordination;
        _radio = radio;
        _session = session;
        _selectedPilot = selectedPilot;
        _window = window;
        _remoteAccess = remoteAccess;
        _lineColours = lineColours;
        _audio = audio;
        _meter = new InputLevelMeter(audio, SendInputLevel);
        _audio.DevicesChanged += OnDevicesChanged;
        _audio.KeysChanged += OnKeysChanged;
        _playback = playback;
        _afk = afk;
        _alerts = alerts;
        _effects = effects;
        _calls = new CallHistory(time);
        _calls.Update(_coordination.GetLines());
        _calls.Changed += OnCallsChanged;

        _coordination.LinesChanged += OnLinesChanged;
        _radio.StationsChanged += OnStationsChanged;
        _radio.TransmittingChanged += OnTransmittingChanged;
        _session.SessionChanged += OnSessionChanged;
        _selectedPilot.SelectedPilotChanged += OnSelectedPilotChanged;
        if (_window is not null)
        {
            _window.FullscreenChanged += OnFullscreenChanged;
            _window.AlwaysOnTopChanged += OnAlwaysOnTopChanged;
            _window.MiniChanged += OnMiniChanged;
        }

        _playback.StateChanged += OnPlaybackStateChanged;
        _playback.RecordingsChanged += OnPlaybackRecordingsChanged;
        _playback.SettingsChanged += OnPlaybackSettingsChanged;
        _subscriptions = [bus.Subscribe<AfkChanged>(_ => Emit(Events.Afk, _afk.GetState()))];
        _alerts.BlockedChanged += OnBlockedChanged;
        _alerts.SettingsChanged += OnAlertSettingsChanged;
        _effects.SettingsChanged += OnEffectsChanged;
    }

    /// <summary>
    /// Raised with a serialized event message, to be sent to every connected UI. Can be raised on any thread.
    /// </summary>
    public event Action<string>? Broadcast;

    /// <summary>
    /// Raised with the IDs of some UIs (as given to <see cref="HandleMessage(string, string, CancellationToken)"/>) and
    /// a serialized event message, to be sent to those UIs only. Can be raised on any thread.
    /// </summary>
    public event Action<IReadOnlyCollection<string>, string>? Send;

    /// <summary>
    /// Handles one message from a UI. Returns the reply to send to that UI, or null if there is none.
    /// </summary>
    public Task<string?> HandleMessage(string message, CancellationToken cancellationToken) =>
        HandleMessage(message, "", cancellationToken);

    /// <summary>
    /// Handles one message from the UI <paramref name="clientId"/> (any ID the caller keeps for the connection).
    /// Returns the reply to send to that UI, or null if there is none. Call <see cref="ClientDisconnected"/> when it goes.
    /// </summary>
    public async Task<string?> HandleMessage(string message, string clientId, CancellationToken cancellationToken)
    {
        string? type, id = null, cmd = null;
        JsonElement args;
        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (root.TryGetProperty("id", out var i)) id = i.GetString();
            if (root.TryGetProperty("cmd", out var c)) cmd = c.GetString();
            args = root.TryGetProperty("args", out var a) ? a.Clone() : default;
        }
        catch (JsonException)
        {
            return null;
        }

        switch (type)
        {
            case "ping":
                return Serialize(new { type = "pong" });

            case "invoke" when id is not null:
                try
                {
                    var data = await Invoke(cmd, args, clientId, cancellationToken);
                    return Serialize(new { type = "response", id, ok = true, data });
                }
                catch (Exception ex)
                {
                    return Serialize(new { type = "response", id, ok = false, error = ex.Message });
                }

            default:
                return null;
        }
    }

    async Task<object?> Invoke(string? cmd, JsonElement args, string clientId, CancellationToken cancellationToken)
    {
        switch (cmd)
        {
            case Commands.GetState:
                return GetState();

            case Commands.Call:
                var dialled = GetLineKey(args);
                _calls.NoteDialled(dialled);
                await _coordination.Call(dialled, cancellationToken);
                return null;

            case Commands.Answer:
                await _coordination.Answer(GetLineKey(args), cancellationToken);
                return null;

            case Commands.HangUp:
                await _coordination.HangUp(GetLineKey(args), cancellationToken);
                return null;

            case Commands.HangUpAll:
                await _coordination.HangUpAll(cancellationToken);
                return null;

            case Commands.SetReceive:
                await _radio.SetReceive(GetString(args, "id"), GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.SetTransmit:
                await _radio.SetTransmit(GetString(args, "id"), GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.StationOptions:
                return await _radio.GetStationOptions(cancellationToken);

            case Commands.AddStation:
                await _radio.AddStation(GetString(args, "name"), GetBool(args, "group"), cancellationToken);
                return null;

            case Commands.PushToTalk:
                await SetPushToTalk(clientId, GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.HoldTransmit:
                await SetHoldTransmit(clientId, GetString(args, "id"), GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.RemoveStation:
                await _radio.RemoveStation(GetString(args, "id"), cancellationToken);
                return null;

            case Commands.WindowZoom:
                return await GetWindow().ChangeZoom(GetZoomChange(args), cancellationToken);

            case Commands.WindowGetZoom:
                return await GetWindow().GetZoom(cancellationToken);

            case Commands.WindowSetFullscreen:
                return await GetWindow().SetFullscreen(GetBool(args, "value"), cancellationToken);

            case Commands.WindowGetFullscreen:
                return await GetWindow().IsFullscreen(cancellationToken);

            case Commands.WindowSetMini:
                return await GetWindow().SetMini(GetBool(args, "value"), cancellationToken);

            case Commands.WindowGetMini:
                return await GetWindow().IsMini(cancellationToken);

            case Commands.WindowSetAlwaysOnTop:
                return await GetWindow().SetAlwaysOnTop(GetBool(args, "value"), cancellationToken);

            case Commands.WindowGetAlwaysOnTop:
                return await GetWindow().IsAlwaysOnTop(cancellationToken);

            case Commands.RemoteAccessGet:
                return GetRemoteAccess().GetInfo();

            case Commands.ClearCallHistory:
                _calls.Clear();
                return null;

            case Commands.RemoteAccessDisable:
                return EmitAndReturn(Events.RemoteAccess, await GetRemoteAccess().Disable(cancellationToken));

            case Commands.RemoteAccessEnable:
                return EmitAndReturn(Events.RemoteAccess, await GetRemoteAccess().Enable(cancellationToken));

            case Commands.AudioGetVolumes:
                return await _audio.GetVolumes(cancellationToken);

            case Commands.AudioSetVolume:
                return EmitAndReturn(Events.Volumes, await _audio.SetVolume(
                    GetEnum<VolumeKind>(args, "kind"),
                    GetNumber(args, "value"),
                    cancellationToken));

            case Commands.AudioGetDevices:
                return await _audio.GetDevices(cancellationToken);

            case Commands.AudioSetDevice:
                return EmitAndReturn(Events.Devices, await _audio.SetDevice(
                    GetEnum<AudioDeviceKind>(args, "kind"),
                    GetString(args, "id"),
                    cancellationToken));

            case Commands.AudioSetRealisticHf:
                return EmitAndReturn(Events.Devices,
                    await _audio.SetRealisticHf(GetBool(args, "value"), cancellationToken));

            case Commands.AudioSetMuteInput:
                return EmitAndReturn(Events.Keys, await _audio.SetMuteInput(GetBool(args, "value"), cancellationToken));

            case Commands.AudioSetSpeakerTones:
                return EmitAndReturn(Events.Keys,
                    await _audio.SetSpeakerTones(GetBool(args, "value"), cancellationToken));

            case Commands.AudioMeterStart:
                _meter.Start(clientId);
                return null;

            case Commands.AudioMeterStop:
                _meter.Stop(clientId);
                return null;

            case Commands.AudioSetEffects:
                return _effects.UpdateSettings(GetSettings<EffectsSettings>(args));

            case Commands.PlaybackPlay:
                _playback.Play(GetLong(args, "id"), GetBool(args, "continuous"));
                return null;

            case Commands.PlaybackPlayLatest:
                _playback.PlayLatest();
                return null;

            case Commands.PlaybackPause:
                _playback.Pause();
                return null;

            case Commands.PlaybackResume:
                _playback.Resume();
                return null;

            case Commands.PlaybackStop:
                _playback.Stop();
                return null;

            case Commands.PlaybackDeleteAll:
                _playback.DeleteAll();
                return null;

            case Commands.PlaybackSetSettings:
                return _playback.UpdateSettings(GetSettings<PlaybackSettings>(args));

            case Commands.SetAfk:
                _afk.Set(GetBool(args, "value"));
                return null;

            case Commands.AlertsSetSettings:
                return _alerts.UpdateSettings(GetSettings<AlertSettings>(args));

            default:
                throw new InvalidOperationException($"Unknown command: {cmd}");
        }
    }

    public StateSnapshot GetState()
    {
        var lines = _coordination.GetLines();
        return new StateSnapshot(
            _session.GetSession(),
            _selectedPilot.GetSelectedPilot(),
            lines,
            _coordination.GetTabs(lines),
            _radio.GetStations(),
            _radio.Transmitting,
            _audio.GetKeys(),
            _calls.GetCalls(),
            _lineColours?.GetLineColours(),
            _playback.GetSnapshot(),
            _afk.GetState(),
            _alerts.GetSnapshot(),
            _effects.GetSettings());
    }

    IDesktopWindow GetWindow() =>
        _window ?? throw new InvalidOperationException("There is no VSCS window to change");

    IRemoteAccess GetRemoteAccess() =>
        _remoteAccess ?? throw new InvalidOperationException("Access from other devices is not available");

    static ZoomChange GetZoomChange(JsonElement args) =>
        GetString(args, "change") switch
        {
            "increase" => ZoomChange.Increase,
            "decrease" => ZoomChange.Decrease,
            "reset" => ZoomChange.Reset,
            var change => throw new ArgumentException($"Unknown zoom change: {change}"),
        };

    static LineKey GetLineKey(JsonElement args) => new(GetString(args, "provider"), GetString(args, "id"));

    static string GetString(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new ArgumentException($"The argument {name} is missing");

    static long GetLong(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : throw new ArgumentException($"The argument {name} is missing");

    static double GetNumber(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : throw new ArgumentException($"The argument {name} is missing");

    // A camelCase name, as the UI sends enums
    static T GetEnum<T>(JsonElement args, string name) where T : struct, Enum =>
        Enum.TryParse<T>(GetString(args, name), ignoreCase: true, out var value) && Enum.IsDefined(typeof(T), value)
            ? value
            : throw new ArgumentException($"Unknown {name}: {GetString(args, name)}");

    static T GetSettings<T>(JsonElement args) where T : class =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty("settings", out var value)
        && value.ValueKind == JsonValueKind.Object
            ? value.Deserialize<T>(JsonOptions) ?? throw new ArgumentException("The argument settings is missing")
            : throw new ArgumentException("The argument settings is missing");

    static bool GetBool(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty(name, out var value)
        && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new ArgumentException($"The argument {name} is missing");

    void OnLinesChanged(object? sender, EventArgs e)
    {
        var lines = _coordination.GetLines();
        Emit(Events.Lines, lines);
        Emit(Events.Tabs, _coordination.GetTabs(lines));
        _calls.Update(lines);
    }

    void OnCallsChanged(object? sender, EventArgs e) => Emit(Events.CallHistory, _calls.GetCalls());

    void OnStationsChanged(object? sender, EventArgs e) => Emit(Events.Stations, _radio.GetStations());

    void OnTransmittingChanged(object? sender, EventArgs e) => Emit(Events.Transmitting, _radio.Transmitting);

    void OnSessionChanged(object? sender, EventArgs e) => Emit(Events.Session, _session.GetSession());

    void OnSelectedPilotChanged(object? sender, EventArgs e) => Emit(Events.SelectedPilot, _selectedPilot.GetSelectedPilot());

    void OnFullscreenChanged(bool fullscreen) => Emit(Events.WindowFullscreen, fullscreen);

    void OnAlwaysOnTopChanged(bool alwaysOnTop) => Emit(Events.WindowAlwaysOnTop, alwaysOnTop);

    void OnMiniChanged(bool mini) => Emit(Events.WindowMini, mini);

    void SendInputLevel(IReadOnlyCollection<string> clientIds, double level) =>
        Send?.Invoke(clientIds, Serialize(new { type = "event", name = Events.InputLevel, payload = level }));

    void OnKeysChanged(object? sender, EventArgs e) => Emit(Events.Keys, _audio.GetKeys());

    async void OnDevicesChanged(object? sender, EventArgs e)
    {
        try
        {
            Emit(Events.Devices, await _audio.GetDevices(CancellationToken.None));
        }
        catch
        {
            // The UIs keep the devices they have; they ask again on opening the settings
        }
    }

    // Tells every UI of a change one made (each settings page follows the others), and returns it as the reply
    T EmitAndReturn<T>(string name, T payload) where T : notnull
    {
        Emit(name, payload);
        return payload;
    }

    // Raised about five times a second: sent only when it differs from the last one sent
    void OnPlaybackStateChanged(object? sender, EventArgs e) => EmitIfChanged(Events.PlaybackState, _playback.GetState());

    void OnPlaybackRecordingsChanged(object? sender, EventArgs e) => Emit(Events.PlaybackRecordings, _playback.GetRecordings());

    void OnPlaybackSettingsChanged(object? sender, EventArgs e) => Emit(Events.PlaybackSettings, _playback.GetSettings());


    // Raised about five times a second, as for the playback state
    void OnBlockedChanged(object? sender, EventArgs e) => EmitIfChanged(Events.Blocked, _alerts.GetBlocked());

    void OnAlertSettingsChanged(object? sender, EventArgs e) => Emit(Events.AlertSettings, _alerts.GetSettings());

    void OnEffectsChanged(object? sender, EventArgs e) => Emit(Events.Effects, _effects.GetSettings());

    void EmitIfChanged(string name, object payload)
    {
        var message = Serialize(new { type = "event", name, payload });
        lock (_lastSent)
        {
            if (_lastSent.TryGetValue(name, out var last) && last == message) return;
            _lastSent[name] = message;
        }

        Broadcast?.Invoke(message);
    }

    void Emit(string name, object? payload) => Broadcast?.Invoke(Serialize(new { type = "event", name, payload }));

    static string Serialize(object value) => JsonSerializer.Serialize(value, JsonOptions);

    /// <summary>
    /// The UI <paramref name="clientId"/> has gone: it lets go of push to talk and of a Tx key it held, so a dropped
    /// tablet cannot leave the controller transmitting.
    /// </summary>
    public async Task ClientDisconnected(string clientId)
    {
        _meter.Stop(clientId);
        try
        {
            await SetPushToTalk(clientId, false, CancellationToken.None);
        }
        finally
        {
            await SetHoldTransmit(clientId, null, false, CancellationToken.None);
        }
    }

    // Letting go is only the holder's to do: another UI's release, or a release with no press, changes nothing
    async Task SetHoldTransmit(string clientId, string? stationId, bool held, CancellationToken cancellationToken)
    {
        await _holdLock.WaitAsync(cancellationToken);
        try
        {
            if (held)
            {
                await _radio.HoldTransmit(stationId!, true, CancellationToken.None);
                _holder = (clientId, stationId!);
            }
            else if (_holder is { } holder && holder.ClientId == clientId)
            {
                _holder = null;
                await _radio.HoldTransmit(holder.StationId, false, CancellationToken.None);
            }
        }
        finally
        {
            _holdLock.Release();
        }
    }

    async Task SetPushToTalk(string clientId, bool pressed, CancellationToken cancellationToken)
    {
        await _pushToTalkLock.WaitAsync(cancellationToken);
        try
        {
            var wasHeld = _pushToTalkHolders.Count > 0;
            if (pressed) _pushToTalkHolders.Add(clientId);
            else _pushToTalkHolders.Remove(clientId);

            var held = _pushToTalkHolders.Count > 0;
            if (held != wasHeld)
            {
                try
                {
                    await _radio.SetPushToTalk(held, CancellationToken.None);
                }
                catch when (pressed)
                {
                    // Not transmitting after all, so the next press tries again
                    _pushToTalkHolders.Remove(clientId);
                    throw;
                }
            }
        }
        finally
        {
            _pushToTalkLock.Release();
        }
    }

    public void Dispose()
    {
        _coordination.LinesChanged -= OnLinesChanged;
        _calls.Changed -= OnCallsChanged;
        _radio.StationsChanged -= OnStationsChanged;
        _radio.TransmittingChanged -= OnTransmittingChanged;
        _session.SessionChanged -= OnSessionChanged;
        _selectedPilot.SelectedPilotChanged -= OnSelectedPilotChanged;
        _meter.Dispose();
        _audio.DevicesChanged -= OnDevicesChanged;
        _audio.KeysChanged -= OnKeysChanged;
        if (_window is not null)
        {
            _window.FullscreenChanged -= OnFullscreenChanged;
            _window.AlwaysOnTopChanged -= OnAlwaysOnTopChanged;
            _window.MiniChanged -= OnMiniChanged;
        }

        _playback.StateChanged -= OnPlaybackStateChanged;
        _playback.RecordingsChanged -= OnPlaybackRecordingsChanged;
        _playback.SettingsChanged -= OnPlaybackSettingsChanged;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _alerts.BlockedChanged -= OnBlockedChanged;
        _alerts.SettingsChanged -= OnAlertSettingsChanged;
        _effects.SettingsChanged -= OnEffectsChanged;
    }
}
