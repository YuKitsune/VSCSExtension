using System.Reflection;
using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Radio;
using VSCSExtension.VatSys.Hooks;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's VSCS frequencies, through vatSys's public plugin API.
/// </summary>
sealed class VatSysRadioProvider(ILogger<VatSysRadioProvider> logger) : IRadioProvider, IDisposable
{
    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot and _transmitting are read from any thread, under _gate.
    Dictionary<string, VSCSFrequency> _frequenciesById = new();
    IReadOnlyList<RadioStation> _snapshot = [];
    bool _transmitting;
    bool _started;

    // Only on vatSys's UI thread: this pressed push to talk, and has not let go yet
    bool _pushToTalk;

    // vatSys's PTT keys set Audio.Transmitting, whose setter keys the radio (AFV) and raises TransmittingChanged. vatSys
    // has no public way to do this, so push to talk sets it as the keys do.
    static readonly Lazy<Action<bool>?> SetTransmitting = new(() =>
    {
        var setter = typeof(Audio)
            .GetProperty(nameof(Audio.Transmitting), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?.GetSetMethod(nonPublic: true);
        return setter is null ? null : value => setter.Invoke(null, [value]);
    });

    public event EventHandler? StationsChanged;

    public event EventHandler? TransmittingChanged;

    public bool Transmitting
    {
        get
        {
            lock (_gate)
            {
                return _transmitting;
            }
        }
    }

    /// <summary>
    /// The taps on Audio for VATSIM's receivers, which hear each call as it comes in. Set while the hooks are in; until
    /// then, and if vatSys cannot be hooked, nothing is receiving and nothing is called over.
    /// </summary>
    internal AudioHook? Receivers { get; set; }

    public bool Receiving => Receivers?.IsReceiving ?? false;

    public IReadOnlyList<uint> CalledOverFrequencies() => Receivers?.CalledOverFrequencies() ?? [];

    public string FrequencyName(uint frequencyHz) => VatSysBridge.FrequencyName(frequencyHz);

    /// <summary>Starts following vatSys's frequencies. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        if (_started)
            return;
        
        _started = true;
        Audio.VSCSFrequenciesChanged += OnFrequenciesChanged;
        Audio.TransmittingChanged += OnTransmittingChanged;
        Network.ValidATCChanged += OnValidAtcChanged;
        Network.Connected += OnValidAtcChanged;
        
        Refresh();
        OnTransmittingChanged(null, EventArgs.Empty);

        // Cross-coupling is on by default, whatever vatSys started with
        try
        {
            ApplyCrossCoupled(true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot turn on cross-coupling");
        }
    }

    // vatSys's cross-coupling is Audio.GroupFrequencies (the Group key of its VSCS setup page): while it is on, vatSys
    // tells Audio for Voice to cross-couple the transceivers of the frequencies with TX on. vatSys raises no event when
    // it changes, so this keeps its own copy, read from any thread.
    public bool CrossCoupled => Volatile.Read(ref _crossCoupled);

    bool _crossCoupled;

    public event EventHandler? CrossCoupledChanged;

    public Task SetCrossCoupled(bool crossCoupled, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => ApplyCrossCoupled(crossCoupled));
    }

    // Call on vatSys's UI thread. Setting it makes vatSys send the cross-couple group to Audio for Voice.
    void ApplyCrossCoupled(bool crossCoupled)
    {
        Audio.GroupFrequencies = crossCoupled;
        Volatile.Write(ref _crossCoupled, Audio.GroupFrequencies);
        logger.LogInformation("Cross-coupling is {State}", _crossCoupled ? "on" : "off");
        CrossCoupledChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<RadioStation> GetStations()
    {
        lock (_gate)
        {
            return _snapshot;
        }
    }

    // A frequency that transmits must also receive: TX turns RX on, and RX off turns TX off. RX can be on alone.

    public Task SetReceive(string stationId, bool receive, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var frequency = GetFrequency(stationId);
            if (!receive && frequency.Transmit)
            {
                frequency.Transmit = false;
            }

            frequency.Receive = receive;
        });
    }

    public Task SetTransmit(string stationId, bool transmit, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            if (transmit)
            {
                EnsureMayTransmit();
            }

            var frequency = GetFrequency(stationId);
            if (transmit && !frequency.Receive)
            {
                frequency.Receive = true;
            }

            frequency.Transmit = transmit;
        });
    }

    // First the stations vatSys's own add frequency page offers: the callsigns of the controller's position, its
    // sectors' and its controller info's, then the controller's own callsign. Then every AFV station in range of the
    // controller, by name. Each with its frequency from AFV; a station in range without one cannot be added, so it is
    // left out. Then the profile's other sectors, by position ID, with their frequencies from Sectors.xml. Stations
    // already on the VSCS are left out.
    public async Task<IReadOnlyList<StationOption>> GetStationOptions(CancellationToken cancellationToken)
    {
        var (own, callsign, api, loaded) = await VatSysThread.Run(() =>
        {
            var callsigns = new List<string>();
            var position = MMI.PrimePosition;
            if (position is not null)
            {
                callsigns.AddRange((position.Sectors ?? []).Where(s => s is not null).Select(s => s.Callsign));
                callsigns.AddRange((position.ControllerInfo ?? []).Where(c => c is not null).Select(c => c.Callsign));
            }

            // An observer's callsign is not a station
            if (!Network.IsConnected || Network.ValidATC)
            {
                callsigns.Add(Network.Callsign);
            }

            var names = callsigns
                .Where(c => !string.IsNullOrWhiteSpace(c) && !Facilities.IsObserver(c))
                .Select(c => c.Trim().ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var onVscs = new HashSet<string>(
                Audio.VSCSFrequencies.Where(f => f?.Name is not null).Select(f => f.Name),
                StringComparer.OrdinalIgnoreCase);
            return (names, Network.IsConnected ? Network.Callsign : null, AfvStations.GetApi(), onVscs);
        });

        IReadOnlyList<string> inRange = [];
        IReadOnlyDictionary<string, uint?> frequencies = new Dictionary<string, uint?>();
        if (api is not null && !string.IsNullOrWhiteSpace(callsign))
        {
            try
            {
                inRange = await AfvStations.InRange(api, callsign!);
                frequencies = await AfvStations.FrequenciesOf(api, own.Concat(inRange), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Cannot read the stations in range from AFV");
            }
        }

        var ownSet = new HashSet<string>(own, StringComparer.OrdinalIgnoreCase);
        var others = inRange
            .Where(n => !ownSet.Contains(n) && frequencies.TryGetValue(n, out var f) && f is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Position IDs, and the rest of the profile's sectors (Sectors.xml) with their own frequencies, are read on
        // vatSys's thread
        return await VatSysThread.Run<IReadOnlyList<StationOption>>(() =>
        {
            var options = own.Select(n => (Name: n, Source: StationSource.OwnPosition))
                .Concat(others.Select(n => (Name: n, Source: StationSource.InRange)))
                .Where(s => !loaded.Contains(s.Name))
                .Select(s => new StationOption(
                    s.Name,
                    PositionIds.FindByCallsign(s.Name),
                    frequencies.TryGetValue(s.Name, out var f) ? f : null,
                    s.Source))
                .ToList();

            var offered = new HashSet<string>(own.Concat(others), StringComparer.OrdinalIgnoreCase);
            options.AddRange(PositionIds.All()
                .Where(s => s.Frequency > 0 && !offered.Contains(s.Callsign) && !loaded.Contains(s.Callsign))
                .GroupBy(s => s.Callsign, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(s => s.PositionId ?? s.Callsign, StringComparer.OrdinalIgnoreCase)
                .Select(s => new StationOption(s.Callsign, s.PositionId, s.Frequency, StationSource.Profile)));
            return options;
        });
    }

    public Task SetPushToTalk(bool pressed, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            if (pressed)
            {
                // Already transmitting (the PTT key is down): leave it to the key, and do not let go of it later
                if (_pushToTalk || Audio.Transmitting)
                    return;

                if (!Network.IsConnected)
                    throw new InvalidOperationException("Connect to VATSIM to transmit");

                EnsureMayTransmit();

                var setTransmitting = SetTransmitting.Value
                    ?? throw new InvalidOperationException("This version of vatSys does not let the VSCS transmit");
                setTransmitting(true);
                _pushToTalk = true;
            }
            else
            {
                ReleasePushToTalk();
            }
        });
    }

    // As vatSys's own VSCS, which keys TX only for a controller: an observer may listen, but not transmit. Disconnected,
    // TX can be set up for the next connection. Call on vatSys's UI thread.
    static void EnsureMayTransmit()
    {
        if (Network.IsConnected && !Network.ValidATC)
            throw new InvalidOperationException("Observers cannot transmit");
    }

    // Connected as an observer: no TX on any frequency, and let go of push to talk. Call on vatSys's UI thread.
    void OnValidAtcChanged(object? sender, EventArgs e)
    {
        if (!Network.IsConnected || Network.ValidATC)
            return;

        try
        {
            ReleasePushToTalk();
            foreach (var frequency in Audio.VSCSFrequencies.Where(f => f is { Transmit: true }))
            {
                frequency.Transmit = false;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot stop an observer transmitting");
        }
    }

    // Call on vatSys's UI thread
    void ReleasePushToTalk()
    {
        if (!_pushToTalk)
            return;

        _pushToTalk = false;
        if (Audio.Transmitting)
        {
            SetTransmitting.Value?.Invoke(false);
        }
    }

    public Task RemoveStation(string stationId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var frequency = GetFrequency(stationId);

            // As vatSys's own remove frequency page does. vatSys raises VSCSFrequenciesChanged.
            Audio.RemoveFrequency(frequency);
            logger.LogInformation("Removed the frequency {Name} ({Frequency})", frequency.Name, frequency.Frequency);
        });
    }

    public Task AddStation(string stationName, bool group, CancellationToken cancellationToken)
    {
        var name = stationName.Trim().ToUpperInvariant();
        if (name.Length == 0)
        {
            throw new ArgumentException("Enter a station to add");
        }

        return VatSysThread.Run(() =>
        {
            // vatSys asks Audio for Voice for the station's frequencies, which needs the network
            if (!Network.IsConnected)
            {
                throw new InvalidOperationException("Connect to VATSIM to add frequencies");
            }

            // As vatSys's own add frequency page does. The frequencies arrive through VSCSFrequenciesChanged.
            Audio.LoadFrequency(name, group);
            logger.LogInformation("Asked vatSys to add the frequencies of {Station} (group: {Group})", name, group);
        });
    }

    VSCSFrequency GetFrequency(string stationId)
    {
        return _frequenciesById.TryGetValue(stationId, out var frequency)
            ? frequency
            : throw new KeyNotFoundException($"vatSys has no frequency {stationId}");
    }

    void OnFrequenciesChanged(object? sender, EventArgs e) => Refresh();

    void OnFrequencyChanged(object? sender, EventArgs e) => Refresh();

    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            _transmitting = Audio.Transmitting;
        }

        TransmittingChanged?.Invoke(this, EventArgs.Empty);
    }

    // Runs on vatSys's UI thread: vatSys raises its events there.
    void Refresh()
    {
        try
        {
            foreach (var frequency in _frequenciesById.Values)
            {
                Unsubscribe(frequency);
            }

            var frequenciesById = new Dictionary<string, VSCSFrequency>(StringComparer.Ordinal);
            var snapshot = new List<RadioStation>();
            foreach (var frequency in Audio.VSCSFrequencies.ToArray())
            {
                if (frequency is null)
                    continue;

                var id = $"{frequency.Frequency}:{frequency.Name}";
                if (frequenciesById.ContainsKey(id))
                    continue;

                frequenciesById.Add(id, frequency);
                Subscribe(frequency);
                // Shown by its position ID (SAN), not its callsign (SY-N_APP), as on the real console
                snapshot.Add(new RadioStation(
                    id,
                    PositionIds.ForFrequency(frequency),
                    frequency.Frequency,
                    frequency.Receive,
                    frequency.Transmit,
                    frequency.Receiving,
                    frequency.ReceivingCallsigns?.ToArray() ?? []));
            }

            _frequenciesById = frequenciesById;
            lock (_gate)
            {
                _snapshot = snapshot;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read the vatSys frequencies");
            return;
        }

        StationsChanged?.Invoke(this, EventArgs.Empty);
    }

    void Subscribe(VSCSFrequency frequency)
    {
        frequency.ReceiveChanged += OnFrequencyChanged;
        frequency.TransmitChanged += OnFrequencyChanged;
        frequency.ReceivingChanged += OnFrequencyChanged;
    }

    void Unsubscribe(VSCSFrequency frequency)
    {
        frequency.ReceiveChanged -= OnFrequencyChanged;
        frequency.TransmitChanged -= OnFrequencyChanged;
        frequency.ReceivingChanged -= OnFrequencyChanged;
    }

    /// <summary>Stops following vatSys's frequencies. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
            return;
        
        _started = false;

        // An old build must not leave the controller transmitting
        try
        {
            ReleasePushToTalk();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot release push to talk");
        }

        Audio.VSCSFrequenciesChanged -= OnFrequenciesChanged;
        Audio.TransmittingChanged -= OnTransmittingChanged;
        Network.ValidATCChanged -= OnValidAtcChanged;
        Network.Connected -= OnValidAtcChanged;
        
        foreach (var frequency in _frequenciesById.Values)
        {
            Unsubscribe(frequency);
        }
        
        _frequenciesById.Clear();
    }

    // StopAsync normally stops the provider first, on the UI thread
    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
