using Microsoft.Extensions.Logging;
using vatsys;
using VatSysExtensions.Core;
using VSCSExtension.Core;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Atis.Messages;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.VatSys;

/// <summary>
/// The voice ATISes on the air, from vatSys, and vatSys's one ATIS monitor (<see cref="Audio.VSCSATISMonitor"/>): the
/// receive-only radio that its VSCS's Monitor ATIS key turns on.
/// </summary>
/// <remarks>
/// <para>
/// The controller's own ATISes are those whose voice vatSys has uploaded to Audio for VATSIM (its ATIS bots), with the
/// frequency and place of the ATIS's network connection. The others are the ATIS callsigns among the controllers
/// vatSys sees on the network, which are those within visibility range. Each is heard from its aerodrome, where the
/// ATIS plugin, like vatSys, puts its voice, so the monitor this sets up listens from there too. An ATIS whose place is not
/// known has no key: Audio for VATSIM needs one for the monitor.
/// </para>
/// <para>
/// vatSys only ever sets the monitor up for the controller's first ATIS, and has no API to point it elsewhere, so this
/// does it by reflection (<see cref="VatSysBridge.NewAtisMonitor"/>), as the ATIS plugin's own monitor keys do. If this
/// vatSys does not have what is needed, it says so once, and there are no ATIS monitor keys.
/// </para>
/// <para>
/// Publishes <see cref="AtisStateChanged"/>, with the ATISes and what the monitor receives, when it starts and when vatSys
/// says the controllers on the network, the controller's ATIS
/// connections or the monitor's receive changed. vatSys says nothing when it swaps in a new monitor, which it does each
/// time the controller's first ATIS updates, so while this has pointed the monitor at an ATIS it looks for a swap every
/// 250 ms; the check stops when it stops listening.
/// </para>
/// </remarks>
sealed class VatSysAtisProvider : IAtisProvider, IStartable, IDisposable
{
    readonly IMessageBus _bus;
    readonly ILogger _logger;
    readonly bool _supported;
    readonly System.Windows.Forms.Timer _swapCheck = new() { Interval = 250 };

    // UI thread only: the monitor this made, which goes back to vatSys's own when it stops listening; where each ATIS
    // transmits from, by callsign; and the aerodromes' places, which do not move
    VSCSFrequency? _made;
    VSCSFrequency? _watched; // The monitor whose receive this follows
    bool _started;
    readonly Dictionary<string, Coordinate> _places = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Coordinate> _aerodromes = new(StringComparer.OrdinalIgnoreCase);

    public VatSysAtisProvider(IMessageBus bus, ILogger<VatSysAtisProvider> logger, IErrorWindow errorWindow)
    {
        _bus = bus;
        _logger = logger;
        var missing = VatSysBridge.ValidateAtisMonitor();
        if (missing is null)
        {
            _supported = true;
        }
        else
        {
            errorWindow.ShowError(logger,
                $"The ATIS monitor keys cannot work with vatSys {VatSysBridge.VatSysVersion} ({missing}).");
        }
    }

    /// <summary>Starts following vatSys. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        if (!_supported || _started)
        {
            return;
        }

        _started = true;
        Network.OnlineATCChanged += OnOnlineAtcChanged;
        Network.ATISConnected += OnChanged;
        Network.ATISDisconnected += OnChanged;
        Network.Connected += OnChanged;
        Network.Disconnected += OnChanged;
        _swapCheck.Tick += OnSwapCheck;
        PublishState();
    }

    void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        Network.OnlineATCChanged -= OnOnlineAtcChanged;
        Network.ATISConnected -= OnChanged;
        Network.ATISDisconnected -= OnChanged;
        Network.Connected -= OnChanged;
        Network.Disconnected -= OnChanged;
        _swapCheck.Tick -= OnSwapCheck;
        _swapCheck.Stop();
        Watch(null);
    }

    public void Dispose()
    {
        VatSysThread.Run(() =>
        {
            Stop();
            _swapCheck.Dispose();
        });
    }

    void OnChanged(object? sender, EventArgs e) => VatSysThread.Run(PublishState);

    void OnOnlineAtcChanged(object? sender, Network.ATCUpdateEventArgs e) => VatSysThread.Run(PublishState);

    // vatSys swapped in a new monitor: what this listens to, or whether it receives, may have changed
    void OnSwapCheck(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(Audio.VSCSATISMonitor, _watched))
        {
            PublishState();
        }
    }

    // UI thread only: follows the receive of the monitor vatSys has now
    void Watch(VSCSFrequency? monitor)
    {
        if (ReferenceEquals(monitor, _watched))
        {
            return;
        }

        if (_watched is not null)
        {
            _watched.ReceiveChanged -= OnChanged;
        }

        _watched = monitor;
        if (monitor is not null && _started)
        {
            monitor.ReceiveChanged += OnChanged;
        }
    }

    // UI thread only: publishes the ATISes on the air and what the monitor receives, and follows that monitor's receive
    void PublishState()
    {
        try
        {
            _bus.Publish(ReadState());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot read the ATISes from vatSys");
        }
    }

    AtisStateChanged ReadState()
    {

        var connections = VatSysBridge.GetAtisConnections();
        var online = Network.GetOnlineATCs ?? [];
        var stations = OwnStations(connections, online);

        // The controller's own ATIS connections, voice or not, are not anyone else's
        var own = new HashSet<string>(
            connections.Where(c => c is { Connected: true }).Select(c => c!.Callsign),
            StringComparer.OrdinalIgnoreCase);
        own.UnionWith(stations.Select(s => s.Callsign));

        var others = new List<AtisStation>();
        foreach (var atc in online)
        {
            var callsign = atc?.Callsign;
            if (callsign is null || Facilities.FromCallsign(callsign) != Facility.Atis || !own.Add(callsign))
            {
                continue;
            }

            if (atc!.Frequencies is not { Length: > 0 } frequencies || AtisFrequencies.FromNetwork(frequencies[0]) is not { } frequency)
            {
                continue;
            }

            if (Place(callsign, atc.Position) is not { } place)
            {
                continue;
            }

            _places[callsign] = place;
            others.Add(new AtisStation(callsign.ToUpperInvariant(), frequency));
        }

        stations.AddRange(others.OrderBy(s => s.Callsign, StringComparer.Ordinal));

        var monitor = Audio.VSCSATISMonitor;
        Watch(monitor);
        return new AtisStateChanged(stations, monitor is { Receive: true } ? monitor.Frequency : null);
    }

    // The controller's own voice ATISes, in vatSys's order (ATIS 1 to 4)
    List<AtisStation> OwnStations(IReadOnlyList<VatSysBridge.AtisConnection?> connections, IReadOnlyList<NetworkATC> online)
    {
        var stations = new List<AtisStation>();
        var bots = VatSysBridge.GetAtisBotCallsigns();
        for (var index = 0; index < bots.Count; index++)
        {
            if (OwnStation(index, bots[index], connections, online) is { } station
                && !stations.Any(s => string.Equals(s.Callsign, station.Callsign, StringComparison.OrdinalIgnoreCase)))
            {
                stations.Add(station);
            }
        }

        return stations;
    }

    // The controller's own ATIS at an index, if its voice is on Audio for VATSIM. The frequency and place come from its
    // network connection, else from how the network sees it.
    AtisStation? OwnStation(
        int index,
        string? callsign,
        IReadOnlyList<VatSysBridge.AtisConnection?> connections,
        IReadOnlyList<NetworkATC> online)
    {
        if (string.IsNullOrWhiteSpace(callsign))
        {
            return null;
        }

        var connection = index < connections.Count && connections[index] is { } c
                         && string.Equals(c.Callsign, callsign, StringComparison.OrdinalIgnoreCase)
            ? c
            : null;
        var atc = online.FirstOrDefault(a => string.Equals(a?.Callsign, callsign, StringComparison.OrdinalIgnoreCase));

        var frequency = (connection is not null ? AtisFrequencies.FromNetwork(connection.Frequency) : null)
                        ?? (atc?.Frequencies is { Length: > 0 } frequencies ? AtisFrequencies.FromNetwork(frequencies[0]) : null);
        if (frequency is null)
        {
            return null;
        }

        if (Place(callsign!, connection?.Position ?? atc?.Position) is not { } place)
        {
            return null;
        }

        _places[callsign!] = place;
        return new AtisStation(callsign!.ToUpperInvariant(), frequency.Value);
    }

    // Where an ATIS transmits from: its aerodrome, else where it says it is on the network
    Coordinate? Place(string callsign, Coordinate? position)
    {
        var separator = callsign.IndexOf('_');
        var aerodrome = separator > 0 ? callsign.Substring(0, separator) : callsign;
        if (!_aerodromes.TryGetValue(aerodrome, out var place))
        {
            try
            {
                place = Airspace2.GetAirport(aerodrome)?.LatLong;
            }
            catch (Exception)
            {
                // Not in this profile's airports
                place = null;
            }

            if (place is not null)
            {
                _aerodromes[aerodrome] = place;
            }
        }

        place ??= position;
        return place is null || (place.Latitude == 0 && place.Longitude == 0) ? null : place;
    }

    public Task Listen(AtisStation station, CancellationToken cancellationToken) => VatSysThread.Run(() =>
    {
        if (!_supported)
        {
            throw new InvalidOperationException("The ATIS monitor is not available with this vatSys");
        }

        var current = Audio.VSCSATISMonitor;
        if (current is not null && current.Frequency == station.Frequency)
        {
            if (!current.Receive)
            {
                current.Receive = true;
            }

            _swapCheck.Start();
            return;
        }

        var place = _places[station.Callsign];
        var monitor = VatSysBridge.NewAtisMonitor(station.Callsign, station.Frequency, place.Latitude, place.Longitude);

        // Assigning it hooks vatSys's handler that tells Audio for VATSIM, so Receive is turned on only after
        VatSysBridge.SetAtisMonitor(monitor);
        _made = monitor;
        Watch(monitor);
        monitor.Receive = true;
        _swapCheck.Start();
    });

    public Task StopListening(CancellationToken cancellationToken) => VatSysThread.Run(() =>
    {
        if (!_supported)
        {
            return;
        }

        var current = Audio.VSCSATISMonitor;
        if (current is { Receive: true })
        {
            // vatSys tells Audio for VATSIM
            current.Receive = false;
        }

        // A monitor made here goes back to what vatSys would have: one on the controller's first ATIS, or none
        if (_made is not null && ReferenceEquals(current, _made))
        {
            VatSysBridge.SetAtisMonitor(VatSysOwnMonitor());
            VatSysBridge.UpdateAfvFrequencies();
        }

        _made = null;
        _swapCheck.Stop();
        Watch(Audio.VSCSATISMonitor);
    });

    // The monitor vatSys sets up for the controller's first ATIS, not listening, or null if its voice is not on the air
    VSCSFrequency? VatSysOwnMonitor()
    {
        var bots = VatSysBridge.GetAtisBotCallsigns();
        if (bots.Count == 0 || OwnStation(0, bots[0], VatSysBridge.GetAtisConnections(), Network.GetOnlineATCs ?? []) is not { } first)
        {
            return null;
        }

        var place = _places[first.Callsign];
        return VatSysBridge.NewAtisMonitor(first.Callsign, first.Frequency, place.Latitude, place.Longitude);
    }
}
