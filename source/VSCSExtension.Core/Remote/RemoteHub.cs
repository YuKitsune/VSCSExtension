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

        /// <summary>
        /// Zooms the vatSys window. Args: <c>{change}</c>, one of increase, decrease, or reset. Returns the new zoom.
        /// </summary>
        public const string WindowZoom = "window_zoom";

        /// <summary>Makes the vatSys window full screen, or not. Args: <c>{value}</c>. Returns whether it is.</summary>
        public const string WindowSetFullscreen = "window_set_fullscreen";

        /// <summary>Moves the vatSys window with the mouse while the button is down. No args.</summary>
        public const string WindowDrag = "window_drag";

        /// <summary>
        /// Resizes the vatSys window by an edge with the mouse while the button is down. Args: <c>{edge}</c>, one of
        /// left, right, top, bottom, top-left, top-right, bottom-left, or bottom-right.
        /// </summary>
        public const string WindowResize = "window_resize";

        /// <summary>Returns whether the vatSys window is full screen. No args.</summary>
        public const string WindowGetFullscreen = "window_get_fullscreen";

        /// <summary>Returns a <see cref="RemoteAccessInfo"/>. No args.</summary>
        public const string RemoteAccessGet = "remote_access_get";

        /// <summary>Allows access from the network. Returns a <see cref="RemoteAccessInfo"/>. No args.</summary>
        public const string RemoteAccessEnable = "remote_access_enable";
    }

    public static class Events
    {
        /// <summary>Payload: <see cref="SessionInfo"/>.</summary>
        public const string Session = "session";

        /// <summary>Payload: every <see cref="CoordinationLine"/>.</summary>
        public const string Lines = "coordination:lines";

        /// <summary>Payload: every <see cref="RadioStation"/>.</summary>
        public const string Stations = "radio:stations";

        /// <summary>Payload: true while transmitting.</summary>
        public const string Transmitting = "radio:transmitting";

        /// <summary>Payload: true while the vatSys window is full screen.</summary>
        public const string WindowFullscreen = "window:fullscreen";
    }

    /// <summary>Everything the UI shows. The UI asks for it when it connects, then follows the events.</summary>
    public sealed record StateSnapshot(
        SessionInfo Session,
        IReadOnlyList<CoordinationLine> Lines,
        IReadOnlyList<RadioStation> Stations,
        bool Transmitting,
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

    public RemoteHub(
        CoordinationService coordination,
        IRadioProvider radio,
        ISessionProvider session,
        IDesktopWindow? window = null,
        IRemoteAccess? remoteAccess = null,
        ILineColourProvider? lineColours = null)
    {
        _coordination = coordination;
        _radio = radio;
        _session = session;
        _window = window;
        _remoteAccess = remoteAccess;
        _lineColours = lineColours;

        _coordination.LinesChanged += OnLinesChanged;
        _radio.StationsChanged += OnStationsChanged;
        _radio.TransmittingChanged += OnTransmittingChanged;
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
    public async Task<string?> HandleMessage(string message, CancellationToken cancellationToken)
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
                    var data = await Invoke(cmd, args, cancellationToken);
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

    async Task<object?> Invoke(string? cmd, JsonElement args, CancellationToken cancellationToken)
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

            case Commands.SetReceive:
                await _radio.SetReceive(GetString(args, "id"), GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.SetTransmit:
                await _radio.SetTransmit(GetString(args, "id"), GetBool(args, "value"), cancellationToken);
                return null;

            case Commands.WindowZoom:
                return await GetWindow().ChangeZoom(GetZoomChange(args), cancellationToken);

            case Commands.WindowSetFullscreen:
                return await GetWindow().SetFullscreen(GetBool(args, "value"), cancellationToken);

            case Commands.WindowDrag:
                await GetWindow().BeginDrag(cancellationToken);
                return null;

            case Commands.WindowResize:
                await GetWindow().BeginResize(GetWindowEdge(args), cancellationToken);
                return null;

            case Commands.WindowGetFullscreen:
                return await GetWindow().IsFullscreen(cancellationToken);

            case Commands.RemoteAccessGet:
                return GetRemoteAccess().GetInfo();

            case Commands.RemoteAccessEnable:
                return await GetRemoteAccess().Enable(cancellationToken);

            default:
                throw new InvalidOperationException($"Unknown command: {cmd}");
        }
    }

    public StateSnapshot GetState() => new(
        _session.GetSession(),
        _coordination.GetLines(),
        _radio.GetStations(),
        _radio.Transmitting,
        _lineColours?.GetLineColours());

    IDesktopWindow GetWindow() =>
        _window ?? throw new InvalidOperationException("There is no VSCS window to change");

    IRemoteAccess GetRemoteAccess() =>
        _remoteAccess ?? throw new InvalidOperationException("Access from other devices is not available");

    static WindowEdge GetWindowEdge(JsonElement args) =>
        GetString(args, "edge") switch
        {
            "left" => WindowEdge.Left,
            "right" => WindowEdge.Right,
            "top" => WindowEdge.Top,
            "bottom" => WindowEdge.Bottom,
            "top-left" => WindowEdge.TopLeft,
            "top-right" => WindowEdge.TopRight,
            "bottom-left" => WindowEdge.BottomLeft,
            "bottom-right" => WindowEdge.BottomRight,
            var edge => throw new ArgumentException($"Unknown window edge: {edge}"),
        };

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

    void OnLinesChanged(object? sender, EventArgs e) => Emit(Events.Lines, _coordination.GetLines());

    void OnStationsChanged(object? sender, EventArgs e) => Emit(Events.Stations, _radio.GetStations());

    void OnTransmittingChanged(object? sender, EventArgs e) => Emit(Events.Transmitting, _radio.Transmitting);

    void OnSessionChanged(object? sender, EventArgs e) => Emit(Events.Session, _session.GetSession());

    void OnFullscreenChanged(bool fullscreen) => Emit(Events.WindowFullscreen, fullscreen);

    void Emit(string name, object payload) => Broadcast?.Invoke(Serialize(new { type = "event", name, payload }));

    static string Serialize(object value) => JsonSerializer.Serialize(value, JsonOptions);

    public void Dispose()
    {
        _coordination.LinesChanged -= OnLinesChanged;
        _radio.StationsChanged -= OnStationsChanged;
        _radio.TransmittingChanged -= OnTransmittingChanged;
        _session.SessionChanged -= OnSessionChanged;
        if (_window is not null)
        {
            _window.FullscreenChanged -= OnFullscreenChanged;
        }
    }
}
