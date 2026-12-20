using System.Text.Json;
using System.Text.Json.Serialization;
using VSCSExtension.Core.Coordination;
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

        /// <summary>Turns cross-coupling (CPL) on or off. Args: <c>{value}</c>.</summary>
        public const string SetCrossCoupled = "radio_set_cross_coupled";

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
    }

    public static class Events
    {
        /// <summary>Payload: <see cref="SessionInfo"/>.</summary>
        public const string Session = "session";

        /// <summary>Payload: every <see cref="CoordinationLine"/>.</summary>
        public const string Lines = "coordination:lines";

        /// <summary>Payload: every <see cref="DirectAccessTab"/>, with its keys at their cells. Sent after <see cref="Lines"/>.</summary>
        public const string Tabs = "coordination:tabs";

        /// <summary>Payload: every <see cref="RadioStation"/>.</summary>
        public const string Stations = "radio:stations";

        /// <summary>Payload: true while transmitting.</summary>
        public const string Transmitting = "radio:transmitting";

        /// <summary>Payload: true while the frequencies the controller transmits on are cross-coupled.</summary>
        public const string CrossCoupled = "radio:cross_coupled";

        /// <summary>Payload: true while the vatSys window is full screen.</summary>
        public const string WindowFullscreen = "window:fullscreen";

        /// <summary>The call history, newest first.</summary>
        public const string CallHistory = "calls:history";
    }

    /// <summary>Everything the UI shows. The UI asks for it when it connects, then follows the events.</summary>
    public sealed record StateSnapshot(
        SessionInfo Session,
        IReadOnlyList<CoordinationLine> Lines,
        IReadOnlyList<DirectAccessTab> Tabs,
        IReadOnlyList<RadioStation> Stations,
        bool Transmitting,
        bool CrossCoupled,
        IReadOnlyList<CallRecord> Calls,
        LineColours? LineColours);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    readonly CoordinationService _coordination;
    readonly IRadioProvider _radio;
    readonly ISessionProvider _session;
    readonly IDesktopWindow? _window;
    readonly IRemoteAccess? _remoteAccess;
    readonly ILineColourProvider? _lineColours;
    readonly CallHistory _calls;

    // The UIs holding push to talk down. The controller transmits while any does.
    readonly HashSet<string> _pushToTalkHolders = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _pushToTalkLock = new(1, 1);

    public RemoteHub(
        CoordinationService coordination,
        IRadioProvider radio,
        ISessionProvider session,
        IDesktopWindow? window = null,
        IRemoteAccess? remoteAccess = null,
        ILineColourProvider? lineColours = null,
        Func<DateTimeOffset>? now = null)
    {
        _coordination = coordination;
        _radio = radio;
        _session = session;
        _window = window;
        _remoteAccess = remoteAccess;
        _lineColours = lineColours;
        _calls = new CallHistory(now);
        _calls.Update(_coordination.GetLines());
        _calls.Changed += OnCallsChanged;

        _coordination.LinesChanged += OnLinesChanged;
        _radio.StationsChanged += OnStationsChanged;
        _radio.TransmittingChanged += OnTransmittingChanged;
        _radio.CrossCoupledChanged += OnCrossCoupledChanged;
        _session.SessionChanged += OnSessionChanged;
        if (_window is not null)
        {
            _window.FullscreenChanged += OnFullscreenChanged;
        }
    }

    /// <summary>
    /// Raised with a serialized event message, to be sent to every connected UI. Can be raised on any thread.
    /// </summary>
    public event Action<string>? Broadcast;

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

            case Commands.SetCrossCoupled:
                await _radio.SetCrossCoupled(GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.PushToTalk:
                await SetPushToTalk(clientId, GetBool(args, "value"), cancellationToken);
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

            case Commands.RemoteAccessGet:
                return GetRemoteAccess().GetInfo();

            case Commands.ClearCallHistory:
                _calls.Clear();
                return null;

            case Commands.RemoteAccessDisable:
                return await GetRemoteAccess().Disable(cancellationToken);

            case Commands.RemoteAccessEnable:
                return await GetRemoteAccess().Enable(cancellationToken);

            default:
                throw new InvalidOperationException($"Unknown command: {cmd}");
        }
    }

    public StateSnapshot GetState()
    {
        var lines = _coordination.GetLines();
        return new StateSnapshot(
            _session.GetSession(),
            lines,
            _coordination.GetTabs(lines),
            _radio.GetStations(),
            _radio.Transmitting,
            _radio.CrossCoupled,
            _calls.GetCalls(),
            _lineColours?.GetLineColours());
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

    void OnCrossCoupledChanged(object? sender, EventArgs e) => Emit(Events.CrossCoupled, _radio.CrossCoupled);

    void OnSessionChanged(object? sender, EventArgs e) => Emit(Events.Session, _session.GetSession());

    void OnFullscreenChanged(bool fullscreen) => Emit(Events.WindowFullscreen, fullscreen);

    void Emit(string name, object payload) => Broadcast?.Invoke(Serialize(new { type = "event", name, payload }));

    static string Serialize(object value) => JsonSerializer.Serialize(value, JsonOptions);

    /// <summary>
    /// The UI <paramref name="clientId"/> has gone: it lets go of push to talk, so a dropped tablet cannot leave the
    /// controller transmitting.
    /// </summary>
    public Task ClientDisconnected(string clientId) => SetPushToTalk(clientId, false, CancellationToken.None);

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
        _radio.CrossCoupledChanged -= OnCrossCoupledChanged;
        _session.SessionChanged -= OnSessionChanged;
        if (_window is not null)
        {
            _window.FullscreenChanged -= OnFullscreenChanged;
        }
    }
}
