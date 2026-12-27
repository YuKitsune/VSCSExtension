using System.Text.Json;
using System.Text.Json.Serialization;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Afk.Messages;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Atis.Messages;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Audio.Messages;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Messages;
using VSCSExtension.Core.Radar;
using VSCSExtension.Core.Radar.Messages;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Remote.Messages;
using VSCSExtension.Core.Session;
using VSCSExtension.Core.Session.Messages;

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

        /// <summary>
        /// Applies and saves how line calls are taken. Args: <c>{settings}</c>, a <see cref="CoordinationSettings"/>.
        /// Returns them as applied.
        /// </summary>
        public const string CoordinationSetSettings = "coordination_set_settings";

        /// <summary>Args: <c>{id, value}</c>.</summary>
        public const string SetReceive = "radio_set_rx";

        /// <summary>Args: <c>{id, value}</c>.</summary>
        public const string SetTransmit = "radio_set_tx";

        /// <summary>Turns cross-coupling on, for every frequency. No args.</summary>
        public const string Couple = "radio_couple";

        /// <summary>Turns cross-coupling off, for every frequency. No args.</summary>
        public const string Uncouple = "radio_uncouple";

        /// <summary>Returns the stations to offer when adding a frequency (<see cref="StationOption"/>s). No args.</summary>
        public const string StationOptions = "radio_station_options";

        /// <summary>Adds a station's frequencies. Args: <c>{name, group}</c>.</summary>
        public const string AddStation = "radio_add";

        /// <summary>
        /// Begins transmitting for this UI. Args: <c>{id?}</c>; with a frequency's <c>id</c>, on that frequency alone.
        /// The controller transmits while any UI is transmitting, and a UI that disconnects ends its transmission.
        /// </summary>
        public const string BeginTransmitting = "radio_transmit_begin";

        /// <summary>Ends transmitting for this UI. No args.</summary>
        public const string EndTransmitting = "radio_transmit_end";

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

        /// <summary>Puts the vatSys window in mini mode (small, showing one frequency), or not. Args: <c>{value}</c>. Returns whether it is.</summary>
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
        /// Sets a volume. Args: kind (a <see cref="VolumeKind"/>), value (a level, 0 to 1). Returns the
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

        /// <summary>Mutes the microphone, or unmutes it. Args: value. Returns the <see cref="AudioOptions"/>.</summary>
        public const string AudioSetMuteInput = "audio_set_mute_input";

        /// <summary>Plays the VSCS's tones on the speaker too, or not. Args: value. Returns the <see cref="AudioOptions"/>.</summary>
        public const string AudioSetSpeakerTones = "audio_set_speaker_tones";

        /// <summary>Plays all the VSCS's audio on the speaker too. No args. Returns the <see cref="AudioOptions"/>.</summary>
        public const string AudioSendAllToSpeaker = "audio_send_all_to_speaker";

        /// <summary>Stops playing all the VSCS's audio on the speaker. No args. Returns the <see cref="AudioOptions"/>.</summary>
        public const string AudioStopSendingAllToSpeaker = "audio_stop_sending_all_to_speaker";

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
        /// Replaces and saves the UI's own preferences. Args: <c>{settings}</c>, a <see cref="UiPreferences"/>: any JSON
        /// object, kept as it is. Returns them as kept.
        /// </summary>
        public const string UiSetPreferences = "ui_set_preferences";

        /// <summary>
        /// Plays a recording from the start, instead of any recording playing. Args: <c>{id, continuous}</c>; played
        /// continuously, it carries on into the next newer recording. Fails if the recording is no longer kept.
        /// </summary>
        public const string PlaybackPlay = "playback_play";

        /// <summary>Plays the newest transmission received, if there is one. No args.</summary>
        public const string PlaybackPlayLatest = "playback_play_latest";

        /// <summary>Pauses the recording playing. No args.</summary>
        public const string PlaybackPause = "playback_pause";

        /// <summary>Carries on with the paused recording. No args.</summary>
        public const string PlaybackResume = "playback_resume";

        /// <summary>Stops the replay. No args.</summary>
        public const string PlaybackStop = "playback_stop";

        /// <summary>Stops any replay and deletes every recording kept. No args.</summary>
        public const string PlaybackDeleteAll = "playback_delete_all";

        /// <summary>
        /// Applies and saves the recording and replay settings. Args: <c>{settings}</c>, a <see cref="PlaybackSettings"/>.
        /// Returns them as applied.
        /// </summary>
        public const string PlaybackSetSettings = "playback_set_settings";

        /// <summary>Turns AFK (the controller is away) on or off. Args: <c>{value}</c>.</summary>
        public const string SetAfk = "afk_set";

        /// <summary>
        /// Applies and saves the alert settings. Args: <c>{settings}</c>, an <see cref="AlertSettings"/>. Returns them as
        /// applied.
        /// </summary>
        public const string AlertsSetSettings = "alerts_set_settings";

        /// <summary>Listens to an ATIS, instead of any other. Args: <c>{callsign}</c>.</summary>
        public const string AtisListen = "atis_listen";

        /// <summary>Stops listening to the ATIS received. No args.</summary>
        public const string AtisStopListening = "atis_stop_listening";
    }

    public static class Events
    {
        /// <summary>Payload: <see cref="SessionInfo"/>.</summary>
        public const string Session = "session";

        /// <summary>Payload: the <see cref="Radar.SelectedPilot"/>, or null.</summary>
        public const string SelectedPilot = "radar:selected_pilot";

        /// <summary>Payload: every <see cref="CoordinationLine"/>.</summary>
        public const string Lines = "coordination:lines";

        /// <summary>Payload: every <see cref="RadioStation"/>.</summary>
        public const string Stations = "radio:stations";

        /// <summary>Payload: true while transmitting.</summary>
        public const string Transmitting = "radio:transmitting";

        /// <summary>Payload: true while cross-coupling is on.</summary>
        public const string CrossCoupling = "radio:cross-coupling";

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

        /// <summary>The <see cref="AudioOptions"/>, after any UI changes one, or they change in vatSys.</summary>
        public const string AudioOptions = "audio:options";

        /// <summary>The <see cref="AudioDevices"/>, after any UI chooses one, or they change in vatSys.</summary>
        public const string Devices = "audio:devices";

        /// <summary>The <see cref="RemoteAccessInfo"/>, after access from other devices is turned on or off.</summary>
        public const string RemoteAccess = "remote_access";

        /// <summary>The <see cref="EffectsSettings"/>, after any UI changes them.</summary>
        public const string Effects = "audio:effects";

        /// <summary>The <see cref="UiPreferences"/>, after any UI changes them.</summary>
        public const string UiPreferences = "ui:preferences";

        /// <summary>The <see cref="CoordinationSettings"/>, after any UI changes them.</summary>
        public const string CoordinationSettings = "coordination:settings";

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

        /// <summary>Payload: every <see cref="AtisMonitor"/>.</summary>
        public const string AtisMonitors = "atis:monitors";
    }

    /// <summary>The whole state. The UI asks for it when it connects, then follows the events.</summary>
    public sealed record StateSnapshot(
        SessionInfo Session,
        SelectedPilot? SelectedPilot,
        IReadOnlyList<CoordinationLine> Lines,
        IReadOnlyList<RadioStation> Stations,
        bool Transmitting,
        AudioOptions AudioOptions,
        IReadOnlyList<CallRecord> Calls,
        LineColours? LineColours,
        PlaybackSnapshot Playback,
        AfkState Afk,
        AlertsSnapshot Alerts,
        EffectsSettings Effects,
        IReadOnlyList<AtisMonitor> AtisMonitors,
        UiPreferences UiPreferences,
        bool IsCrossCouplingOn,
        CoordinationSettings CoordinationSettings);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    readonly CoordinationService _coordination;
    readonly CallHistory _calls;
    readonly IRadioProvider _radio;
    readonly Transmitter _transmitter;
    readonly ISessionProvider _session;
    readonly ISelectedPilotProvider _selectedPilot;
    readonly IDesktopWindow? _window;
    readonly IRemoteAccess? _remoteAccess;
    readonly ILineColourProvider? _lineColours;
    readonly IAudioSettings _audio;
    readonly InputLevelMeter _meter;
    readonly PlaybackService _playback;
    readonly AfkService _afk;
    readonly AlertService _alerts;
    readonly AudioEffects _effects;
    readonly AtisMonitorService _atis;
    readonly UiPreferenceStore _uiPreferences;
    readonly IDisposable[] _subscriptions;

    // The last of each event sent regularly, so that it only goes out again when it has changed
    readonly Dictionary<string, string> _lastSent = new(StringComparer.Ordinal);

    public RemoteHub(
        CoordinationService coordination,
        CallHistory calls,
        IRadioProvider radio,
        Transmitter transmitter,
        ISessionProvider session,
        ISelectedPilotProvider selectedPilot,
        IAudioSettings audio,
        InputLevelMeter meter,
        PlaybackService playback,
        AfkService afk,
        AlertService alerts,
        AudioEffects effects,
        AtisMonitorService atis,
        UiPreferenceStore uiPreferences,
        IMessageBus bus,
        IDesktopWindow? window = null,
        IRemoteAccess? remoteAccess = null,
        ILineColourProvider? lineColours = null)
    {
        _coordination = coordination;
        _calls = calls;
        _radio = radio;
        _transmitter = transmitter;
        _session = session;
        _selectedPilot = selectedPilot;
        _window = window;
        _remoteAccess = remoteAccess;
        _lineColours = lineColours;
        _audio = audio;
        _meter = meter;
        _playback = playback;
        _afk = afk;
        _alerts = alerts;
        _effects = effects;
        _atis = atis;
        _uiPreferences = uiPreferences;

        // The state, as it changes. The handlers run on the bus loop, so each event goes out in order.
        _subscriptions =
        [
            bus.Subscribe<SessionChanged>(m => Emit(Events.Session, m.Session)),
            bus.Subscribe<SelectedPilotChanged>(m => Emit(Events.SelectedPilot, m.Pilot)),
            bus.Subscribe<LinesChanged>(m => Emit(Events.Lines, m.Lines)),
            bus.Subscribe<CallHistoryChanged>(m => Emit(Events.CallHistory, m.Calls)),
            bus.Subscribe<RadioStationsChanged>(m => Emit(Events.Stations, m.Stations)),
            bus.Subscribe<OwnTransmissionStarted>(_ => Emit(Events.Transmitting, true)),
            bus.Subscribe<OwnTransmissionEnded>(_ => Emit(Events.Transmitting, false)),
            bus.Subscribe<CrossCouplingChanged>(m => Emit(Events.CrossCoupling, m.IsOn)),
            bus.Subscribe<WindowFullscreenChanged>(m => Emit(Events.WindowFullscreen, m.Fullscreen)),
            bus.Subscribe<WindowAlwaysOnTopChanged>(m => Emit(Events.WindowAlwaysOnTop, m.AlwaysOnTop)),
            bus.Subscribe<WindowMiniChanged>(m => Emit(Events.WindowMini, m.Mini)),
            bus.Subscribe<RemoteAccessChanged>(m => Emit(Events.RemoteAccess, m.Info)),
            bus.Subscribe<AudioOptionsChanged>(m => Emit(Events.AudioOptions, m.Options)),
            bus.Subscribe<AudioDevicesChanged>(m => Emit(Events.Devices, m.Devices)),
            bus.Subscribe<InputLevelMeasured>(m => SendTo(m.Clients, Events.InputLevel, m.Level)),
            bus.Subscribe<EffectsSettingsChanged>(m => Emit(Events.Effects, m.Settings)),
            bus.Subscribe<UiPreferencesChanged>(m => Emit(Events.UiPreferences, m.Preferences)),
            bus.Subscribe<CoordinationSettingsChanged>(m => Emit(Events.CoordinationSettings, m.Settings)),
            // Published about five times a second: sent only when it differs from the last one sent
            bus.Subscribe<ReplayStateChanged>(m => EmitIfChanged(Events.PlaybackState, m.State)),
            bus.Subscribe<RecordingsChanged>(m => Emit(Events.PlaybackRecordings, m.Recordings)),
            bus.Subscribe<PlaybackSettingsChanged>(m => Emit(Events.PlaybackSettings, m.Settings)),
            bus.Subscribe<AfkChanged>(_ => Emit(Events.Afk, _afk.GetState())),
            // As for the playback state
            bus.Subscribe<BlockedChanged>(m => EmitIfChanged(Events.Blocked, m.Blocked)),
            bus.Subscribe<AlertSettingsChanged>(m => Emit(Events.AlertSettings, m.Settings)),
            bus.Subscribe<AtisMonitorsChanged>(m => Emit(Events.AtisMonitors, m.Monitors)),
        ];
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
            if (root.TryGetProperty("id", out var i))
            {
                id = i.GetString();
            }

            if (root.TryGetProperty("cmd", out var c))
            {
                cmd = c.GetString();
            }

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
                await _coordination.Call(GetLineKey(args), cancellationToken);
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

            case Commands.CoordinationSetSettings:
                return _coordination.UpdateSettings(GetSettings<CoordinationSettings>(args));

            case Commands.SetReceive:
                await _radio.SetReceive(GetString(args, "id"), GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.SetTransmit:
                await _radio.SetTransmit(GetString(args, "id"), GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.Couple:
                await _radio.CoupleFrequencies(cancellationToken);
                return null;

            case Commands.Uncouple:
                await _radio.UncoupleFrequencies(cancellationToken);
                return null;

            case Commands.StationOptions:
                return await _radio.GetStationOptions(cancellationToken);

            case Commands.AddStation:
                await _radio.AddStation(GetString(args, "name"), GetBool(args, "group"), cancellationToken);
                return null;

            case Commands.BeginTransmitting:
                await _transmitter.Begin(clientId, GetOptionalString(args, "id"), cancellationToken);
                return null;

            case Commands.EndTransmitting:
                await _transmitter.End(clientId, cancellationToken);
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
                return await GetRemoteAccess().Disable(cancellationToken);

            case Commands.RemoteAccessEnable:
                return await GetRemoteAccess().Enable(cancellationToken);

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
                return EmitAndReturn(Events.AudioOptions, await _audio.SetMuteInput(GetBool(args, "value"), cancellationToken));

            case Commands.AudioSetSpeakerTones:
                return EmitAndReturn(Events.AudioOptions,
                    await _audio.SetSpeakerTones(GetBool(args, "value"), cancellationToken));

            case Commands.AudioSendAllToSpeaker:
                return EmitAndReturn(Events.AudioOptions, await _audio.SendAllAudioToSpeaker(cancellationToken));

            case Commands.AudioStopSendingAllToSpeaker:
                return EmitAndReturn(Events.AudioOptions, await _audio.StopSendingAllAudioToSpeaker(cancellationToken));

            case Commands.AudioMeterStart:
                _meter.Start(clientId);
                return null;

            case Commands.AudioMeterStop:
                _meter.Stop(clientId);
                return null;

            case Commands.UiSetPreferences:
                return _uiPreferences.UpdatePreferences(GetSettings<UiPreferences>(args));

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

            case Commands.AtisListen:
                await _atis.Listen(GetString(args, "callsign"), cancellationToken);
                return null;

            case Commands.AtisStopListening:
                await _atis.StopListening(cancellationToken);
                return null;

            default:
                throw new InvalidOperationException($"Unknown command: {cmd}");
        }
    }

    public StateSnapshot GetState()
    {
        return new StateSnapshot(
            _session.GetSession(),
            _selectedPilot.GetSelectedPilot(),
            _coordination.GetLines(),
            _radio.GetStations(),
            _radio.Transmitting,
            _audio.GetOptions(),
            _calls.GetCalls(),
            _lineColours?.GetLineColours(),
            _playback.GetSnapshot(),
            _afk.GetState(),
            _alerts.GetSnapshot(),
            _effects.GetSettings(),
            _atis.GetMonitors(),
            _uiPreferences.GetPreferences(),
            _radio.IsCrossCouplingOn,
            _coordination.GetSettings());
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

    static string? GetOptionalString(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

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

    // Tells every UI of a change one made (so every UI follows it), and returns it as the reply
    T EmitAndReturn<T>(string name, T payload) where T : notnull
    {
        Emit(name, payload);
        return payload;
    }

    void EmitIfChanged(string name, object payload)
    {
        var message = Serialize(new { type = "event", name, payload });
        lock (_lastSent)
        {
            if (_lastSent.TryGetValue(name, out var last) && last == message)
            {
                return;
            }

            _lastSent[name] = message;
        }

        Broadcast?.Invoke(message);
    }

    void Emit(string name, object? payload) => Broadcast?.Invoke(Serialize(new { type = "event", name, payload }));

    void SendTo(IReadOnlyCollection<string> clientIds, string name, object payload) =>
        Send?.Invoke(clientIds, Serialize(new { type = "event", name, payload }));

    static string Serialize(object value) => JsonSerializer.Serialize(value, JsonOptions);

    /// <summary>
    /// The UI <paramref name="clientId"/> has gone: its meter stops, and its transmission ends, so a dropped tablet
    /// cannot leave the controller transmitting.
    /// </summary>
    public Task ClientDisconnected(string clientId)
    {
        _meter.Stop(clientId);
        return _transmitter.End(clientId, CancellationToken.None);
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
    }
}
