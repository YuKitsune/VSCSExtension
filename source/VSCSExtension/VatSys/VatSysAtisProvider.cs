using System.Reflection;
using GeoVR.Shared;
using Microsoft.Extensions.Logging;
using vatsys;
using VatSysExtensions.Core;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Coordination;

namespace VSCSExtension.VatSys;

/// <summary>
/// The voice ATISes on the air, from vatSys, and vatSys's one ATIS monitor (<see cref="Audio.VSCSATISMonitor"/>): the
/// receive-only radio that its VSCS's Monitor ATIS key turns on.
/// </summary>
/// <remarks>
/// <para>
/// The controller's own ATISes are those whose voice vatSys has uploaded to Audio for VATSIM (its ATIS bots), with the
/// frequency, place and letter of the ATIS's network connection. The others are the ATIS callsigns among the controllers
/// vatSys sees on the network, which are those within visibility range. Each is heard from its aerodrome, where the
/// ATIS plugin, like vatSys, puts its voice.
/// </para>
/// <para>
/// vatSys only ever sets the monitor up for the controller's first ATIS, and has no API to point it elsewhere, so this
/// does it by reflection, as the ATIS plugin's own monitor keys do: a new monitor at the ATIS, with one transceiver 100 m
/// above the ground, as vatSys makes its own. If this vatSys does not have what is needed, it says so once, and there
/// are no ATIS keys.
/// </para>
/// </remarks>
sealed class VatSysAtisProvider : IAtisProvider
{
    // As vatSys's monitor, and the ATIS's own voice
    const double HeightAglM = 100;

    readonly ILogger _logger;
    readonly IErrorWindow _errorWindow;
    volatile bool _supported;

    // UI thread only: the monitor this made, which goes back to vatSys's own when it stops listening, and the aerodromes'
    // places, which do not move
    VSCSFrequency? _made;
    readonly Dictionary<string, Coordinate> _aerodromes = new(StringComparer.OrdinalIgnoreCase);

    public VatSysAtisProvider(ILogger<VatSysAtisProvider> logger, IErrorWindow errorWindow)
    {
        _logger = logger;
        _errorWindow = errorWindow;

        var missing = Internals.Missing();
        if (missing is null)
        {
            _supported = true;
        }
        else
        {
            errorWindow.ShowError(logger,
                $"The ATIS monitor keys cannot work with vatSys {typeof(Audio).Assembly.GetName().Version} ({missing}).");
        }
    }

    public Task<AtisState> GetState(CancellationToken cancellationToken) => VatSysThread.Run(() =>
    {
        if (!_supported)
        {
            return AtisState.None;
        }

        var connections = Internals.AtisConnections();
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
                continue;

            if (atc!.Frequencies is not { Length: > 0 } frequencies || AtisFrequencies.FromNetwork(frequencies[0]) is not { } frequency)
                continue;

            if (Place(callsign, atc.Position) is not { } place)
                continue;

            others.Add(new AtisStation(callsign.ToUpperInvariant(), frequency, place.Latitude, place.Longitude, Own: false));
        }

        stations.AddRange(others.OrderBy(s => s.Callsign, StringComparer.Ordinal));

        var monitor = Audio.VSCSATISMonitor;
        return new AtisState(stations, monitor is { Receive: true } ? monitor.Frequency : null);
    });

    // The controller's own voice ATISes, in vatSys's order (ATIS 1 to 4)
    List<AtisStation> OwnStations(IReadOnlyList<Internals.AtisConnection?> connections, IReadOnlyList<NetworkATC> online)
    {
        var stations = new List<AtisStation>();
        var bots = Internals.BotCallsigns();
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
        IReadOnlyList<Internals.AtisConnection?> connections,
        IReadOnlyList<NetworkATC> online)
    {
        if (string.IsNullOrWhiteSpace(callsign))
            return null;

        var connection = index < connections.Count && connections[index] is { } c
                         && string.Equals(c.Callsign, callsign, StringComparison.OrdinalIgnoreCase)
            ? c
            : null;
        var atc = online.FirstOrDefault(a => string.Equals(a?.Callsign, callsign, StringComparison.OrdinalIgnoreCase));

        var frequency = (connection is not null ? AtisFrequencies.FromNetwork(connection.Frequency) : null)
                        ?? (atc?.Frequencies is { Length: > 0 } frequencies ? AtisFrequencies.FromNetwork(frequencies[0]) : null);
        if (frequency is null)
            return null;

        if (Place(callsign!, connection?.Position ?? atc?.Position) is not { } place)
            return null;

        char? letter = connection is not null && char.IsLetter(connection.Letter) ? char.ToUpperInvariant(connection.Letter) : null;
        return new AtisStation(callsign!.ToUpperInvariant(), frequency.Value, place.Latitude, place.Longitude, Own: true, letter);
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
            throw new InvalidOperationException("The ATIS monitor is not available with this vatSys");

        var current = Audio.VSCSATISMonitor;
        if (current is not null && current.Frequency == station.Frequency)
        {
            if (!current.Receive)
            {
                current.Receive = true;
            }

            return;
        }

        var monitor = Internals.NewMonitor(station.Callsign, station.Frequency, station.Latitude, station.Longitude);

        // Assigning it hooks vatSys's handler that tells Audio for VATSIM, so Receive is turned on only after
        Internals.SetMonitor(monitor);
        _made = monitor;
        monitor.Receive = true;
    });

    public Task StopListening(CancellationToken cancellationToken) => VatSysThread.Run(() =>
    {
        if (!_supported)
            return;

        var current = Audio.VSCSATISMonitor;
        if (current is { Receive: true })
        {
            // vatSys tells Audio for VATSIM
            current.Receive = false;
        }

        // A monitor made here goes back to what vatSys would have: one on the controller's first ATIS, or none
        if (_made is not null && ReferenceEquals(current, _made))
        {
            Internals.SetMonitor(VatSysOwnMonitor());
            Internals.UpdateFrequencies();
        }

        _made = null;
    });

    // The monitor vatSys sets up for the controller's first ATIS, not listening, or null if its voice is not on the air
    VSCSFrequency? VatSysOwnMonitor()
    {
        var bots = Internals.BotCallsigns();
        if (bots.Count == 0 || OwnStation(0, bots[0], Internals.AtisConnections(), Network.GetOnlineATCs ?? []) is not { } first)
            return null;

        return Internals.NewMonitor(first.Callsign, first.Frequency, first.Latitude, first.Longitude);
    }

    /// <summary>The vatSys internals the ATIS monitor needs, found by reflection.</summary>
    static class Internals
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        // The controller's ATIS connections to the network: Network.Instance.Atis, AtisConnection[4]
        static readonly FieldInfo? NetworkInstance = typeof(Network).GetField("Instance", Any);
        static readonly FieldInfo? NetworkAtis = typeof(Network).GetField("Atis", Any);
        static readonly Type? ConnectionType = typeof(Network).Assembly.GetType("vatsys.AtisConnection");
        static readonly PropertyInfo? ConnectionCallsign = ConnectionType?.GetProperty("Callsign", Any);
        static readonly PropertyInfo? ConnectionConnected = ConnectionType?.GetProperty("Connected", Any);
        static readonly PropertyInfo? ConnectionPosition = ConnectionType?.GetProperty("Position", Any);
        static readonly PropertyInfo? ConnectionLetter = ConnectionType?.GetProperty("AtisLetter", Any);
        static readonly FieldInfo? ConnectionFrequency = ConnectionType?.GetField("frequency", Any);

        // The callsigns of the ATISes whose voice is uploaded, by index (null when none): AFV.instance.atisBotCallsigns
        static readonly FieldInfo? AfvInstance = typeof(AFV).GetField("instance", Any);
        static readonly FieldInfo? AfvBotCallsigns = typeof(AFV).GetField("atisBotCallsigns", Any);

        // Making and setting the monitor, as vatSys does in AFV.AddOrUpdateBot
        static readonly MethodInfo? MonitorSetter = typeof(Audio).GetProperty("VSCSATISMonitor", Any)?.GetSetMethod(true);
        static readonly ConstructorInfo? FrequencyConstructor = typeof(VSCSFrequency)
            .GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(string), typeof(uint)], null);
        static readonly PropertyInfo? StationTransceivers = typeof(VSCSFrequency).GetProperty("StationTransceivers", Any);
        static readonly MethodInfo? AfvUpdateFrequencies = typeof(AFV).GetMethod("UpdateFrequencies", Any, null, Type.EmptyTypes, null);

        /// <summary>Null if this vatSys has all of it, else what is missing.</summary>
        public static string? Missing()
        {
            var missing = new List<string>();
            void Check(bool present, string name)
            {
                if (!present) missing.Add(name);
            }

            Check(NetworkInstance is not null, "Network.Instance");
            Check(NetworkAtis is not null && NetworkAtis.FieldType.IsArray, "Network.Atis");
            Check(ConnectionCallsign?.PropertyType == typeof(string), "AtisConnection.Callsign");
            Check(ConnectionConnected?.PropertyType == typeof(bool), "AtisConnection.Connected");
            Check(ConnectionPosition?.PropertyType == typeof(Coordinate), "AtisConnection.Position");
            Check(ConnectionLetter?.PropertyType == typeof(char), "AtisConnection.AtisLetter");
            Check(ConnectionFrequency?.FieldType == typeof(int), "AtisConnection.frequency");
            Check(AfvInstance is not null, "AFV.instance");
            Check(AfvBotCallsigns?.FieldType == typeof(string[]), "AFV.atisBotCallsigns");
            Check(MonitorSetter is not null, "Audio.VSCSATISMonitor");
            Check(FrequencyConstructor is not null, "VSCSFrequency(string, uint)");
            Check(StationTransceivers?.PropertyType == typeof(List<StationTransceiverDto>)
                  && StationTransceivers.GetSetMethod(true) is not null, "VSCSFrequency.StationTransceivers");
            Check(AfvUpdateFrequencies is not null, "AFV.UpdateFrequencies");
            return missing.Count == 0 ? null : string.Join(", ", missing);
        }

        /// <summary>One of the controller's ATIS connections to the network.</summary>
        public sealed record AtisConnection(string Callsign, bool Connected, Coordinate? Position, char Letter, int Frequency);

        /// <summary>The controller's ATIS connections, by index; null where there is none.</summary>
        public static IReadOnlyList<AtisConnection?> AtisConnections()
        {
            var network = NetworkInstance!.GetValue(null);
            if (network is null || NetworkAtis!.GetValue(network) is not Array array)
                return [];

            var connections = new List<AtisConnection?>(array.Length);
            foreach (var connection in array)
            {
                connections.Add(connection is null || ConnectionCallsign!.GetValue(connection) is not string callsign
                    ? null
                    : new AtisConnection(
                        callsign,
                        (bool)ConnectionConnected!.GetValue(connection),
                        ConnectionPosition!.GetValue(connection) as Coordinate,
                        (char)ConnectionLetter!.GetValue(connection),
                        (int)ConnectionFrequency!.GetValue(connection)));
            }

            return connections;
        }

        /// <summary>The callsigns of the ATISes whose voice is on Audio for VATSIM, by index; null where none is.</summary>
        public static IReadOnlyList<string?> BotCallsigns()
        {
            var afv = AfvInstance!.GetValue(null);
            return afv is not null && AfvBotCallsigns!.GetValue(afv) is string[] callsigns ? callsigns.ToArray() : [];
        }

        /// <summary>A monitor for an ATIS, not listening: one transceiver at the ATIS, as vatSys makes its own.</summary>
        public static VSCSFrequency NewMonitor(string callsign, uint frequency, double latitude, double longitude)
        {
            var monitor = (VSCSFrequency)FrequencyConstructor!.Invoke([callsign + " ATIS", frequency]);
            StationTransceivers!.SetValue(monitor, new List<StationTransceiverDto>
            {
                new() { HeightAglM = HeightAglM, LatDeg = latitude, LonDeg = longitude }
            });
            return monitor;
        }

        /// <summary>Sets vatSys's monitor, which hooks vatSys's handler for its Receive.</summary>
        public static void SetMonitor(VSCSFrequency? monitor) => MonitorSetter!.Invoke(null, [monitor]);

        /// <summary>Has vatSys send Audio for VATSIM its radios again.</summary>
        public static void UpdateFrequencies() => AfvUpdateFrequencies!.Invoke(null, null);
    }
}
