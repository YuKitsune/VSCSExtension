using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Remote;

namespace VSCSExtension.Hosting;

/// <summary>
/// Serves the web UI, and connects each UI to the <see cref="RemoteHub"/> over a WebSocket at /ws.
/// </summary>
/// <remarks>
/// <para>
/// A small HTTP server on plain sockets, rather than HttpListener. HttpListener hands the listening to Windows' HTTP
/// service, which needs an administrator to reserve the URL, and whose connections the firewall sees as coming to the
/// System process. Our own sockets belong to vatSys, so vatSys's firewall rule lets other devices in, and no setup is
/// needed. (If vatSys has no rule, Windows asks the controller about vatSys, as it does for any program.)
/// </para>
/// <para>
/// It only serves what the UI needs: GET and HEAD of the embedded files, and the WebSocket. Each file is sent on its
/// own connection (Connection: close), which is plenty for a page of a few files.
/// </para>
/// </remarks>
sealed class WebServer : IDisposable
{
    const int MaxMessageBytes = 64 * 1024;
    const int MaxRequestHeadBytes = 16 * 1024;
    const int MaxConnections = 64;
    static readonly TimeSpan RequestHeadTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan WebSocketKeepAlive = TimeSpan.FromSeconds(30);

    // From RFC 6455: added to the client's key to make the Sec-WebSocket-Accept header
    const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    readonly RemoteHub _hub;
    readonly EmbeddedUi _ui;
    readonly ExtensionSettings _settings;
    readonly ILogger<WebServer> _logger;
    readonly ConcurrentDictionary<Guid, Client> _clients = new();
    readonly CancellationTokenSource _stopping = new();
    readonly object _listenersLock = new();
    readonly SemaphoreSlim _connections = new(MaxConnections, MaxConnections);

    List<TcpListener> _listeners = [];

    public WebServer(RemoteHub hub, ExtensionSettings settings, ILogger<WebServer> logger)
    {
        _hub = hub;
        _settings = settings;
        _logger = logger;
        _ui = new EmbeddedUi(typeof(WebServer).Assembly);
        _hub.Broadcast += OnBroadcast;
        _hub.Send += OnSend;
    }

    /// <summary>The address the UI is served at on this computer.</summary>
    public string LocalUrl => $"http://localhost:{_settings.Port}/";

    /// <summary>Other devices on the network can open the UI.</summary>
    public bool ListeningOnNetwork { get; private set; }

    /// <summary>
    /// Starts listening: on the network if access from other devices is on, otherwise on this computer only. Returns a
    /// warning to show the controller if it cannot listen on the network (it then listens on this computer only),
    /// otherwise null.
    /// </summary>
    public string? Start()
    {
        string? error = null;
        if (_settings.AllowRemoteAccess && TryListenOnNetwork(out error))
        {
            return null;
        }

        lock (_listenersLock)
        {
            _listeners = StartListeners(IPAddress.Loopback, IPAddress.IPv6Loopback);
        }

        _logger.LogInformation("Serving the VSCS at {Url}", LocalUrl);
        return _settings.AllowRemoteAccess
            ? $"The VSCS can only be opened on this computer: it cannot listen on the network ({error})."
            : null;
    }

    /// <summary>
    /// Listens on every network, as well as this computer, if it is not already. Returns false, with the reason, if the
    /// port cannot be opened (another program uses it, say).
    /// </summary>
    public bool TryListenOnNetwork(out string? error)
    {
        error = null;
        lock (_listenersLock)
        {
            if (ListeningOnNetwork)
            {
                return true;
            }

            // The loopback listeners hold the port, so let it go first. Connected UIs keep their connections.
            var previous = _listeners;
            StopListeners(previous);

            try
            {
                // Both IPv4 and IPv6, on every network, this computer included
                var listener = new TcpListener(IPAddress.IPv6Any, _settings.Port);
                listener.Server.DualMode = true;
                listener.Start();
                _listeners = [listener];
                _ = AcceptLoop(listener);
            }
            catch (SocketException ex)
            {
                _logger.LogWarning(ex, "Cannot listen on the network");
                error = ex.Message;
                if (previous.Count > 0)
                {
                    _listeners = StartListeners(IPAddress.Loopback, IPAddress.IPv6Loopback);
                }

                return false;
            }

            ListeningOnNetwork = true;
        }

        _logger.LogInformation("Serving the VSCS on the network, on port {Port}", _settings.Port);
        return true;
    }

    /// <summary>
    /// Stops listening on the network, and listens on this computer only. Other devices' UIs are disconnected.
    /// </summary>
    public void StopListeningOnNetwork()
    {
        lock (_listenersLock)
        {
            if (!ListeningOnNetwork)
            {
                return;
            }

            StopListeners(_listeners);
            _listeners = StartListeners(IPAddress.Loopback, IPAddress.IPv6Loopback);
            ListeningOnNetwork = false;
        }

        _logger.LogInformation("Serving the VSCS on this computer only, at {Url}", LocalUrl);
        DisconnectOtherDevices();
    }

    /// <summary>Disconnects every UI that is not on this computer (after the access key changes, say).</summary>
    public void DisconnectOtherDevices()
    {
        foreach (var client in _clients.Values.Where(c => !c.Local))
        {
            client.Abort();
        }
    }

    List<TcpListener> StartListeners(params IPAddress[] addresses)
    {
        var listeners = new List<TcpListener>();
        foreach (var address in addresses)
        {
            var listener = new TcpListener(address, _settings.Port);
            try
            {
                listener.Start();
            }
            catch (SocketException ex) when (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                // A computer without IPv6. The browser falls back to 127.0.0.1.
                _logger.LogDebug(ex, "Cannot listen on {Address}", address);
                continue;
            }

            listeners.Add(listener);
            _ = AcceptLoop(listener);
        }

        return listeners;
    }

    static void StopListeners(IEnumerable<TcpListener> listeners)
    {
        foreach (var listener in listeners)
        {
            try
            {
                listener.Stop();
            }
            catch (SocketException)
            {
                // Already stopped
            }
        }
    }

    async Task AcceptLoop(TcpListener listener)
    {
        while (!_stopping.IsCancellationRequested)
        {
            TcpClient tcpClient;
            try
            {
                tcpClient = await listener.AcceptTcpClientAsync();
            }
            catch (Exception) when (_stopping.IsCancellationRequested || !listener.Server.IsBound)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                // The listener was stopped (to listen on the network instead)
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cannot accept a connection");
                continue;
            }

            if (!_connections.Wait(0))
            {
                tcpClient.Close();
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await HandleConnection(tcpClient);
                }
                finally
                {
                    _connections.Release();
                }
            });
        }
    }

    async Task HandleConnection(TcpClient tcpClient)
    {
        using (tcpClient)
        {
            var remote = tcpClient.Client.RemoteEndPoint as IPEndPoint;

            // Without access from other devices, only this computer is listened to, but check anyway
            if (!ListeningOnNetwork && remote is not null && !IPAddress.IsLoopback(remote.Address))
            {
                return;
            }

            try
            {
                tcpClient.NoDelay = true;
                var stream = tcpClient.GetStream();

                var request = await ReadRequest(tcpClient, stream);
                if (request is null)
                {
                    return;
                }

                if (request.Path == "/ws")
                {
                    await HandleWebSocket(request, remote, stream);
                }
                else
                {
                    await ServeFile(request, stream);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // The browser went away
            }
            catch (Exception ex) when (!_stopping.IsCancellationRequested)
            {
                _logger.LogError(ex, "Cannot handle a request from {Address}", remote);
            }
        }
    }

    sealed record Request(
        string Method,
        string Path,
        IReadOnlyDictionary<string, string> Query,
        IReadOnlyDictionary<string, string> Headers);

    // Reads the request line and headers. Returns null if the request is not valid, or takes too long (the socket is
    // closed). The UI only makes GET requests, which have no body.
    async Task<Request?> ReadRequest(TcpClient tcpClient, NetworkStream stream)
    {
        var buffer = new byte[MaxRequestHeadBytes];
        var length = 0;
        int headEnd;

        // NetworkStream's async reads ignore cancellation on .NET Framework, so close the socket instead
        using (var timeout = new CancellationTokenSource(RequestHeadTimeout))
        using (timeout.Token.Register(tcpClient.Close))
        {
            while ((headEnd = IndexOfHeadEnd(buffer, length)) < 0)
            {
                if (length == buffer.Length)
                {
                    return null;
                }

                var read = await stream.ReadAsync(buffer, length, buffer.Length - length, timeout.Token);
                if (read == 0)
                {
                    return null;
                }

                length += read;
            }
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, headEnd).Split(["\r\n"], StringSplitOptions.None);
        var requestLine = lines[0].Split(' ');
        if (requestLine.Length != 3 || !requestLine[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            return null;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
            }
        }

        var target = requestLine[1];
        var questionMark = target.IndexOf('?');
        var path = questionMark < 0 ? target : target.Substring(0, questionMark);
        var query = questionMark < 0 ? "" : target.Substring(questionMark + 1);

        return new Request(requestLine[0], Uri.UnescapeDataString(path), ParseQuery(query), headers);
    }

    static int IndexOfHeadEnd(byte[] buffer, int length)
    {
        for (var i = 3; i < length; i++)
        {
            if (buffer[i - 3] == '\r' && buffer[i - 2] == '\n' && buffer[i - 1] == '\r' && buffer[i] == '\n')
            {
                return i - 3;
            }
        }

        return -1;
    }

    static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split(['&'], StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            var name = equals < 0 ? pair : pair.Substring(0, equals);
            var value = equals < 0 ? "" : pair.Substring(equals + 1);
            values[Unescape(name)] = Unescape(value);
        }

        return values;

        static string Unescape(string s) => Uri.UnescapeDataString(s.Replace('+', ' '));
    }

    async Task ServeFile(Request request, Stream stream)
    {
        if (request.Method != "GET" && request.Method != "HEAD")
        {
            await WriteResponse(
                stream,
                request,
                405,
                "Method Not Allowed",
                "text/plain; charset=utf-8",
                [.. "Method not allowed"u8]);
            return;
        }

        // Only the Fallout build embeds the UI. Any other build serves a page that says so.
        if (!_ui.HasIndex)
        {
            await WriteResponse(
                stream,
                request,
                200,
                "OK",
                "text/html; charset=utf-8",
                Encoding.UTF8.GetBytes(UiNotBuiltPage),
                "no-cache");
            return;
        }

        if (!_ui.TryGet(request.Path, out var content, out var contentType, out var immutable))
        {
            await WriteResponse(
                stream,
                request,
                404,
                "Not Found",
                "text/plain; charset=utf-8",
                [.. "Not found"u8]);
            return;
        }

        using (content)
        {
            var body = new MemoryStream();
            await content.CopyToAsync(body);
            await WriteResponse(
                stream,
                request,
                200,
                "OK",
                contentType,
                body.ToArray(),
                immutable ? "public, max-age=31536000, immutable" : "no-cache");
        }
    }

    static async Task WriteResponse(
        Stream stream,
        Request request,
        int status,
        string reason,
        string contentType,
        byte[] body,
        string? cacheControl = null)
    {
        var head = new StringBuilder()
            .Append($"HTTP/1.1 {status} {reason}\r\n")
            .Append($"Content-Type: {contentType}\r\n")
            .Append($"Content-Length: {body.Length}\r\n")
            .Append("X-Content-Type-Options: nosniff\r\n")
            .Append("Connection: close\r\n");
        
        if (cacheControl is not null)
        {
            head.Append($"Cache-Control: {cacheControl}\r\n");
        }

        head.Append("\r\n");

        var headBytes = Encoding.ASCII.GetBytes(head.ToString());
        await stream.WriteAsync(headBytes, 0, headBytes.Length);
        if (request.Method != "HEAD")
        {
            await stream.WriteAsync(body, 0, body.Length);
        }

        await stream.FlushAsync();
    }

    const string UiNotBuiltPage =
        """
        <!doctype html>
        <html lang="en">
        <head>
            <meta charset="utf-8">
            <title>VSCS</title>
            <style>
                body { margin: 0; height: 100vh; display: flex; align-items: center; justify-content: center;
                       background: #6b7280; font-family: monospace; }
                main { max-width: 36rem; padding: 1.5rem 2rem; background: #d1d5db; border-radius: 0.375rem; }
                h1 { font-size: 1.25rem; margin-top: 0; }
                code { background: #e5e7eb; padding: 0 0.25rem; }
            </style>
        </head>
        <body>
            <main>
                <h1>The VSCS UI has not been built</h1>
                <p>This build of the extension does not contain the web UI. Only the Fallout build builds and embeds it.</p>
                <p>Build the extension with <code>dotnet fallout Compile</code>, or install it with
                   <code>dotnet fallout InstallExtension</code>.</p>
            </main>
        </body>
        </html>
        """;

    async Task HandleWebSocket(Request request, IPEndPoint? remote, Stream stream)
    {
        if (request.Method != "GET"
            || !HeaderContains(request, "Connection", "upgrade")
            || !HeaderContains(request, "Upgrade", "websocket")
            || !request.Headers.TryGetValue("Sec-WebSocket-Key", out var key)
            || request.Headers.TryGetValue("Sec-WebSocket-Version", out var version) && version != "13")
        {
            await WriteResponse(
                stream,
                request,
                400,
                "Bad Request",
                "text/plain; charset=utf-8",
                [.. "Expected a WebSocket"u8]);
            return;
        }

        // A web page from another site, open in a browser, could otherwise connect and control the VSCS. Browsers
        // always send the page's origin, so only the UI's own pages are let in.
        if (!IsSameOrigin(request))
        {
            _logger.LogWarning("Refused a WebSocket from {Origin}", request.Headers["Origin"]);
            await WriteResponse(stream, request, 403, "Forbidden", "text/plain; charset=utf-8", []);
            return;
        }

        // Anyone on the network can reach the server, so other devices must have the access key (from the QR code)
        var fromThisComputer = remote is not null && IPAddress.IsLoopback(remote.Address);
        if (!fromThisComputer && !HasAccessKey(request))
        {
            _logger.LogWarning("Refused a WebSocket without the access key from {Address}", remote);
            await WriteResponse(stream, request, 401, "Unauthorized", "text/plain; charset=utf-8", []);
            return;
        }

        string accept;
        using (var sha1 = SHA1.Create())
        {
            accept = Convert.ToBase64String(sha1.ComputeHash(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
        }

        var handshake = Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n" +
            "\r\n");
        await stream.WriteAsync(handshake, 0, handshake.Length);
        await stream.FlushAsync();

        var socket = WebSocketProtocol.CreateFromStream(stream, isServer: true, subProtocol: null, WebSocketKeepAlive);
        using var client = new Client(socket, fromThisComputer);
        var id = Guid.NewGuid();
        _clients[id] = client;
        _logger.LogInformation("A VSCS UI connected from {Address}", remote);

        try
        {
            await ReceiveLoop(client, id.ToString("N"));
        }
        finally
        {
            _clients.TryRemove(id, out _);
            // A UI that goes while holding push to talk lets go of it
            try
            {
                await _hub.ClientDisconnected(id.ToString("N"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cannot release push to talk for a VSCS UI that disconnected");
            }
            _logger.LogInformation("A VSCS UI disconnected from {Address}", remote);
        }
    }

    static bool HeaderContains(Request request, string name, string token)
    {
        return request.Headers.TryGetValue(name, out var value)
               && value.Split(',').Any(v => string.Equals(v.Trim(), token, StringComparison.OrdinalIgnoreCase));
    }

    static bool IsSameOrigin(Request request)
    {
        if (!request.Headers.TryGetValue("Origin", out var origin) || string.IsNullOrEmpty(origin))
        {
            return true;
        }

        return request.Headers.TryGetValue("Host", out var host)
               && Uri.TryCreate(origin, UriKind.Absolute, out var originUri)
               && string.Equals(originUri.Authority, host, StringComparison.OrdinalIgnoreCase);
    }

    bool HasAccessKey(Request request)
    {
        if (!request.Query.TryGetValue("key", out var key)
            || string.IsNullOrEmpty(key)
            || string.IsNullOrEmpty(_settings.AccessKey))
        {
            return false;
        }

        // In constant time, so that the time taken does not give the key away
        var given = Encoding.UTF8.GetBytes(key);
        var expected = Encoding.UTF8.GetBytes(_settings.AccessKey);
        var difference = given.Length ^ expected.Length;
        for (var i = 0; i < given.Length; i++)
        {
            difference |= given[i] ^ expected[i % expected.Length];
        }

        return difference == 0;
    }

    async Task ReceiveLoop(Client client, string clientId)
    {
        var buffer = new byte[8 * 1024];
        var message = new MemoryStream();
        var socket = client.Socket;

        while (socket.State == WebSocketState.Open && !_stopping.IsCancellationRequested)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), _stopping.Token);
            }
            catch (Exception) when (_stopping.IsCancellationRequested || socket.State != WebSocketState.Open)
            {
                return;
            }
            catch (WebSocketException)
            {
                return;
            }

            if (result.MessageType == WebSocketMessageType.Close)
            {
                await client.Close(WebSocketCloseStatus.NormalClosure);
                return;
            }

            message.Write(buffer, 0, result.Count);
            if (message.Length > MaxMessageBytes)
            {
                await client.Close(WebSocketCloseStatus.MessageTooBig);
                return;
            }

            if (!result.EndOfMessage)
                continue;

            var text = Encoding.UTF8.GetString(message.ToArray());
            message.SetLength(0);
            if (result.MessageType != WebSocketMessageType.Text)
                continue;

            var reply = await _hub.HandleMessage(text, clientId, _stopping.Token);
            if (reply is not null)
            {
                await client.Send(reply);
            }
        }
    }

    void OnBroadcast(string message)
    {
        foreach (var client in _clients.Values)
        {
            _ = client.Send(message);
        }
    }

    // Client IDs are the Guids the clients are kept by, as given to the hub
    void OnSend(IReadOnlyCollection<string> clientIds, string message)
    {
        foreach (var clientId in clientIds)
        {
            if (Guid.TryParseExact(clientId, "N", out var id) && _clients.TryGetValue(id, out var client))
            {
                _ = client.Send(message);
            }
        }
    }

    public void Dispose()
    {
        _hub.Broadcast -= OnBroadcast;
        _hub.Send -= OnSend;
        _stopping.Cancel();
        foreach (var client in _clients.Values)
        {
            client.Abort();
        }

        lock (_listenersLock)
        {
            StopListeners(_listeners);
            _listeners = [];
        }
    }

    /// <summary>One connected UI. A WebSocket allows only one send at a time, so sends wait for each other.</summary>
    sealed class Client(WebSocket socket, bool local) : IDisposable
    {
        /// <summary>The UI is on this computer, not another device.</summary>
        public bool Local { get; } = local;

        readonly SemaphoreSlim _sendLock = new(1, 1);

        public WebSocket Socket { get; } = socket;

        public async Task Send(string message)
        {
            var bytes = Encoding.UTF8.GetBytes(message);
            await _sendLock.WaitAsync();
            try
            {
                if (Socket.State == WebSocketState.Open)
                {
                    await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true,
                        CancellationToken.None);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or IOException)
            {
                // The UI went away. Its receive loop removes it.
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public async Task Close(WebSocketCloseStatus status)
        {
            try
            {
                await Socket.CloseAsync(status, null, CancellationToken.None);
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException)
            {
                // Already closed
            }
        }

        public void Abort() => Socket.Abort();

        public void Dispose()
        {
            Socket.Dispose();
            _sendLock.Dispose();
        }
    }
}
