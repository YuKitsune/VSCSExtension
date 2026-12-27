using System.Reflection;
using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's VSCS frequencies, through vatSys's public plugin API. Publishes <see cref="RadioStationsChanged"/>,
/// <see cref="OwnTransmissionStarted"/> and <see cref="OwnTransmissionEnded"/>.
/// </summary>
/// <remarks>
/// <para>
/// The additional frequencies of the settings (<see cref="ExtensionSettings.AdditionalFrequencies"/>) are offered for
/// adding beside the stations (<see cref="StationSource.Additional"/>). They are no stations on the network, so each is
/// made as vatSys makes a station's frequency (<see cref="VatSysBridge.NewFrequency"/>), at the transceiver sites of the
/// controller's other frequencies, and announced to the network as the controller's primary frequency (its alias).
/// When the frequencies or their TX change, it follows their sites and the primary frequency. On the VSCS, it is a
/// frequency like any other.
/// </para>
/// <para>
/// Transmitting on one frequency alone moves TX there for the transmission, in one change, and gives back the TX the
/// controller had when the transmission is over (when vatSys says it stopped transmitting: a PTT key may still be down).
/// </para>
/// </remarks>
sealed class VatSysRadioProvider : IRadioProvider, IStartable, IDisposable
{
    readonly IMessageBus _bus;
    readonly ILogger _logger;

    // The additional frequencies of the settings, by name (as vatSys keeps names, in capitals)
    readonly IReadOnlyDictionary<string, uint> _additional;

    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot and _isTransmitting are read from any thread, under _gate.
    Dictionary<string, VSCSFrequency> _frequenciesById = new();
    IReadOnlyList<RadioStation> _snapshot = [];
    bool _isTransmitting;
    bool _isStarted;

    // Only on vatSys's UI thread: vatSys's cross-coupling before the first start changed it, to put back on stop
    bool? _originalCrossCoupling;

    // Only on vatSys's UI thread: BeginTransmitting keyed the radio; and, after transmitting on one frequency alone,
    // the TX to give back when the transmission is over, with the frequency it was on
    bool _hasBegunTransmitting;
    (VSCSFrequency Frequency, IReadOnlyList<VSCSFrequency> Earlier)? _transmitToGiveBack;

    // Only on vatSys's UI thread
    bool _isRefreshing;
    bool _shouldRefreshAgain;
    bool _shouldFollowFrequencies;

    // What this vatSys lacks for additional frequencies, for transmitting on one frequency alone, and for adding
    // frequencies without its limit, or null
    static readonly Lazy<string?> AdditionalMissing = new(VatSysBridge.ValidateAdditionalFrequencies);
    static readonly Lazy<string?> SwitchTransmitMissing = new(VatSysBridge.ValidateSwitchTransmit);
    static readonly Lazy<string?> AddToVscsMissing = new(VatSysBridge.ValidateAddToVscs);

    static bool IsAdditionalSupported => AdditionalMissing.Value is null && IsAddToVscsSupported;
    static bool IsSwitchTransmitSupported => SwitchTransmitMissing.Value is null;
    static bool IsAddToVscsSupported => AddToVscsMissing.Value is null;

    // vatSys's PTT keys set Audio.Transmitting, whose setter keys the radio (AFV) and raises TransmittingChanged. vatSys
    // has no public way to do this, so BeginTransmitting sets it as the keys do.
    static readonly Lazy<Action<bool>?> SetTransmitting = new(() =>
    {
        var setter = typeof(Audio)
            .GetProperty(nameof(Audio.Transmitting), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?.GetSetMethod(nonPublic: true);
        return setter is null ? null : value => setter.Invoke(null, [value]);
    });

    public VatSysRadioProvider(IMessageBus bus, ExtensionSettings settings, ILogger<VatSysRadioProvider> logger)
    {
        _bus = bus;
        _logger = logger;

        var additional = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var frequency in settings.AdditionalFrequencies)
        {
            var name = frequency?.Name?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(name) || frequency!.Hz is not { } hz)
            {
                logger.LogWarning("An additional frequency in the settings has no name or frequency: it is left out");
                continue;
            }

            additional[name!] = hz;
        }

        _additional = additional;
    }

    public bool Transmitting
    {
        get
        {
            lock (_gate)
            {
                return _isTransmitting;
            }
        }
    }

    /// <summary>Starts following vatSys's frequencies. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        if (_isStarted)
        {
            return;
        }

        _isStarted = true;
        Audio.VSCSFrequenciesChanged += OnFrequenciesChanged;
        Audio.TransmittingChanged += OnTransmittingChanged;
        Network.ValidATCChanged += OnValidAtcChanged;
        Network.Connected += OnValidAtcChanged;

        if (_additional.Count > 0 && AdditionalMissing.Value is { } additionalMissing)
        {
            _logger.LogWarning("The additional frequencies cannot work with vatSys {Version} ({Missing})",
                VatSysBridge.VatSysVersion, additionalMissing);
        }

        if (SwitchTransmitMissing.Value is { } switchMissing)
        {
            _logger.LogWarning("Transmitting on one frequency alone cannot work with vatSys {Version} ({Missing})",
                VatSysBridge.VatSysVersion, switchMissing);
        }

        if (AddToVscsMissing.Value is { } addMissing)
        {
            _logger.LogWarning(
                "vatSys {Version} adds the frequencies itself, with its limit, and no additional ones ({Missing})",
                VatSysBridge.VatSysVersion, addMissing);
        }

        Refresh(shouldFollowFrequencies: true);
        OnTransmittingChanged(null, EventArgs.Empty);

        // Cross-coupling is on by default, whatever vatSys started with
        try
        {
            _originalCrossCoupling ??= Audio.GroupFrequencies;
            ApplyCrossCoupling(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot turn on cross-coupling");
        }
    }

    // vatSys's cross-coupling is Audio.GroupFrequencies (the Group key of its VSCS setup page): while it is on, vatSys
    // tells Audio for Voice to cross-couple the transceivers of the frequencies with TX on, so what is said on one goes
    // out on all of them. vatSys raises no event when it changes, so it and the stations are published again. Call on
    // vatSys's UI thread.
    void ApplyCrossCoupling(bool isCoupled)
    {
        Audio.GroupFrequencies = isCoupled;
        _logger.LogInformation("Cross-coupling is {State}", Audio.GroupFrequencies ? "on" : "off");
        _bus.Publish(new CrossCouplingChanged(Audio.GroupFrequencies));
        Refresh(shouldFollowFrequencies: false);
    }

    // A plain read of vatSys's flag: a stale value is put right by the CrossCouplingChanged that follows it
    public bool IsCrossCouplingOn => Audio.GroupFrequencies;

    public Task CoupleFrequencies(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => ApplyCrossCoupling(true));
    }

    public Task UncoupleFrequencies(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => ApplyCrossCoupling(false));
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

            // An additional frequency takes the controller's primary frequency as alias first, so the network never
            // sees its own
            if (transmit && IsAdditional(frequency))
            {
                VatSysBridge.SetAlias(frequency, PrimaryFrequency(StationFrequencies(), frequency.AliasFrequency));
            }

            frequency.Transmit = transmit;
        });
    }

    // First the stations vatSys's own add frequency page offers: the callsigns of the controller's position, its
    // sectors' and its controller info's, then the controller's own callsign, each with its frequency from AFV. Then every
    // sector of the profile, by position ID, with its frequency from Sectors.xml: the own position's too, so the profile
    // has them all. Then the additional frequencies. Those already on the VSCS are left out.
    public async Task<IReadOnlyList<StationOption>> GetStationOptions(CancellationToken cancellationToken)
    {
        var (own, api, loaded) = await VatSysThread.Run(() =>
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
            return (names, AfvStations.GetApi(), onVscs);
        });

        IReadOnlyDictionary<string, uint?> frequencies = new Dictionary<string, uint?>();
        if (api is not null)
        {
            try
            {
                frequencies = await AfvStations.FrequenciesOf(api, own, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Cannot read the stations' frequencies from AFV");
            }
        }

        // Position IDs, and the profile's sectors (Sectors.xml) with their own frequencies, are read on
        // vatSys's thread
        return await VatSysThread.Run<IReadOnlyList<StationOption>>(() =>
        {
            var options = own
                .Where(n => !loaded.Contains(n))
                .Select(n => new StationOption(
                    n,
                    PositionIds.FindByCallsign(n),
                    frequencies.TryGetValue(n, out var f) ? f : null,
                    StationSource.OwnPosition))
                .ToList();

            options.AddRange(PositionIds.All()
                .Where(s => s.Frequency > 0 && !loaded.Contains(s.Callsign))
                .GroupBy(s => s.Callsign, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(s => s.PositionId ?? s.Callsign, StringComparer.OrdinalIgnoreCase)
                .Select(s => new StationOption(s.Callsign, s.PositionId, s.Frequency, StationSource.Profile)));

            if (IsAdditionalSupported)
            {
                options.AddRange(_additional
                    .Where(a => !loaded.Contains(a.Key))
                    .Select(a => new StationOption(a.Key, null, a.Value, StationSource.Additional)));
            }

            return options;
        });
    }

    public Task BeginTransmitting(string? stationId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            if (_hasBegunTransmitting)
            {
                return;
            }

            // Already transmitting (the PTT key is down): leave it to the key, and do not let go of it later. TX cannot
            // move to one frequency in the middle of it.
            if (Audio.Transmitting)
            {
                if (stationId is not null)
                {
                    throw new InvalidOperationException("Already transmitting");
                }

                return;
            }

            if (!Network.IsConnected)
            {
                throw new InvalidOperationException("Connect to VATSIM to transmit");
            }

            EnsureMayTransmit();

            var setTransmitting = SetTransmitting.Value
                ?? throw new InvalidOperationException("This version of vatSys does not let the VSCS transmit");
            if (stationId is not null)
            {
                TransmitOnlyOn(GetFrequency(stationId));
            }

            try
            {
                setTransmitting(true);
            }
            catch
            {
                GiveBackTransmit();
                throw;
            }

            _hasBegunTransmitting = true;
        });
    }

    public Task EndTransmitting(CancellationToken cancellationToken) => VatSysThread.Run(EndOwnTransmission);

    // Moves TX to the frequency alone, to transmit on it, and keeps the TX the controller had to give back. Pressed
    // again before that came back, it is still the TX to give back. Call on vatSys's UI thread.
    void TransmitOnlyOn(VSCSFrequency frequency)
    {
        if (!IsSwitchTransmitSupported)
        {
            throw new InvalidOperationException("This version of vatSys does not let the VSCS transmit on one frequency alone");
        }

        var earlier = _transmitToGiveBack?.Earlier ?? Audio.VSCSFrequencies.Where(f => f is { Transmit: true }).ToList();
        SwitchTransmit([frequency]);
        _transmitToGiveBack = (frequency, earlier);
    }

    // After transmitting on one frequency alone: the TX the controller had, back on the frequencies still on the VSCS.
    // Not if TX was turned on elsewhere meanwhile (another UI, vatSys's own VSCS): that is the controller's choice now.
    // Call on vatSys's UI thread, when the transmission is over.
    void GiveBackTransmit()
    {
        if (_transmitToGiveBack is not var (frequency, earlier))
        {
            return;
        }

        _transmitToGiveBack = null;
        var all = Audio.VSCSFrequencies.Where(f => f is not null).ToList();
        if (all.Any(f => f != frequency && f.Transmit))
        {
            return;
        }

        SwitchTransmit(earlier.Where(all.Contains).ToList());
    }

    // As vatSys's own VSCS, which keys TX only for a controller: an observer may listen, but not transmit. Disconnected,
    // TX can be set up for the next connection. Call on vatSys's UI thread.
    static void EnsureMayTransmit()
    {
        if (Network.IsConnected && !Network.ValidATC)
        {
            throw new InvalidOperationException("Observers cannot transmit");
        }
    }

    // Connected as an observer: no TX on any frequency, and the transmission ended. Call on vatSys's UI thread.
    void OnValidAtcChanged(object? sender, EventArgs e)
    {
        if (!Network.IsConnected || Network.ValidATC)
        {
            return;
        }

        try
        {
            EndOwnTransmission();
            _transmitToGiveBack = null;
            foreach (var frequency in Audio.VSCSFrequencies.Where(f => f is { Transmit: true }))
            {
                frequency.Transmit = false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot stop an observer transmitting");
        }
    }

    // Lets go of the radio, and gives back the TX after transmitting on one frequency alone, unless a PTT key keeps the
    // transmission going: then it comes back when vatSys says the transmission is over. Call on vatSys's UI thread.
    void EndOwnTransmission()
    {
        if (!_hasBegunTransmitting)
        {
            return;
        }

        _hasBegunTransmitting = false;
        if (Audio.Transmitting)
        {
            SetTransmitting.Value?.Invoke(false);
        }

        if (!Audio.Transmitting)
        {
            GiveBackTransmit();
        }
    }

    public Task RemoveStation(string stationId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var frequency = GetFrequency(stationId);

            // As vatSys's own remove frequency page does. vatSys raises VSCSFrequenciesChanged.
            Audio.RemoveFrequency(frequency);
            _logger.LogInformation("Removed the frequency {Name} ({Frequency})", frequency.Name, frequency.Frequency);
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
            if (_additional.TryGetValue(name, out var hz))
            {
                AddAdditional(name, hz);
                return;
            }

            // vatSys asks Audio for Voice for the station's frequencies, which needs the network
            if (!Network.IsConnected)
            {
                throw new InvalidOperationException("Connect to VATSIM to add frequencies");
            }

            // The frequencies arrive through VSCSFrequenciesChanged. The look-up is not waited for: a UI's commands run
            // one at a time, and ending a transmission must not wait for the network.
            _logger.LogInformation("Adding the frequencies of {Station} (group: {Group})", name, group);
            if (IsAddToVscsSupported)
            {
                _ = AddFrequenciesOf(name, group);
                return;
            }

            // As vatSys's own add frequency page does, with its limit
            Audio.LoadFrequency(name, group);
        });
    }

    // Looks up a station's frequencies and puts them on vatSys's VSCS, as vatSys's own add frequency page does, but
    // without its limit
    async Task AddFrequenciesOf(string station, bool group)
    {
        try
        {
            var frequencies = await VatSysBridge.LookUpFrequencies(station, group).ConfigureAwait(false);
            await VatSysThread.Run(() =>
            {
                if (!_isStarted || !Network.IsConnected)
                {
                    return;
                }

                frequencies ??= [];
                foreach (var frequency in frequencies)
                {
                    AddToVscs(frequency);
                }

                _logger.LogInformation("Added the frequencies of {Station}", station);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot add the frequencies of {Station}", station);
        }
    }

    // A failed handler of vatSys's event does not stop the frequency from being added, or the next ones
    void AddToVscs(VSCSFrequency frequency)
    {
        try
        {
            VatSysBridge.AddToVscs(frequency);
        }
        catch (AggregateException ex)
        {
            _logger.LogWarning(ex, "A handler of VSCSFrequenciesChanged failed");
        }
    }

    // Puts an additional frequency on vatSys's VSCS, at the transceiver sites of the stations' frequencies, as vatSys
    // puts any frequency there. Call on vatSys's UI thread.
    void AddAdditional(string name, uint hz)
    {
        if (!IsAdditionalSupported)
        {
            throw new InvalidOperationException("This version of vatSys does not let the VSCS add additional frequencies");
        }

        var stations = StationFrequencies();
        if (!VatSysBridge.HasSites(stations))
        {
            throw new InvalidOperationException($"{name} uses the transceivers of your frequencies: add one of them first");
        }

        AddToVscs(VatSysBridge.NewFrequency(name, hz, PrimaryFrequency(stations), stations));
        _logger.LogInformation("Added the additional frequency {Name} ({Frequency})", name, hz);
    }

    VSCSFrequency GetFrequency(string stationId)
    {
        return _frequenciesById.TryGetValue(stationId, out var frequency)
            ? frequency
            : throw new KeyNotFoundException($"vatSys has no frequency {stationId}");
    }

    // vatSys raises these on other threads too: it adds frequencies on a thread pool thread, and Audio for VATSIM sets
    // Receiving on its own. On the UI thread they run at once. The additional frequencies follow the list of frequencies
    // and their TX, not who is transmitting on them, which changes most often.
    void OnFrequenciesChanged(object? sender, EventArgs e) =>
        _ = VatSysThread.Run(() => Refresh(shouldFollowFrequencies: true));

    void OnTransmitChanged(object? sender, EventArgs e) =>
        _ = VatSysThread.Run(() => Refresh(shouldFollowFrequencies: true));

    void OnFrequencyChanged(object? sender, EventArgs e) =>
        _ = VatSysThread.Run(() => Refresh(shouldFollowFrequencies: false));

    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        bool isTransmitting;
        lock (_gate)
        {
            isTransmitting = Audio.Transmitting;
            if (isTransmitting != _isTransmitting)
            {
                if (isTransmitting)
                {
                    _bus.Publish(new OwnTransmissionStarted());
                }
                else
                {
                    _bus.Publish(new OwnTransmissionEnded());
                }
            }

            _isTransmitting = isTransmitting;
        }

        if (isTransmitting)
        {
            return;
        }

        // The transmission is over: the TX after transmitting on one frequency alone comes back. vatSys's PTT keys change
        // it on its input thread, so this goes to the UI thread, where a new transmission may have begun meanwhile.
        _ = VatSysThread.Run(() =>
        {
            if (!_isStarted || _hasBegunTransmitting || Audio.Transmitting)
            {
                return;
            }

            try
            {
                GiveBackTransmit();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cannot give back the TX after transmitting on one frequency alone");
            }
        });
    }

    // Call on vatSys's UI thread. Following the frequencies changes vatSys's frequencies, which raises events that would
    // refresh again: the refresh runs again after this one instead, until nothing changes.
    void Refresh(bool shouldFollowFrequencies)
    {
        if (!_isStarted)
        {
            return;
        }

        _shouldFollowFrequencies |= shouldFollowFrequencies;
        if (_isRefreshing)
        {
            _shouldRefreshAgain = true;
            return;
        }

        _isRefreshing = true;
        try
        {
            do
            {
                _shouldRefreshAgain = false;
                PublishStations();

                if (_shouldFollowFrequencies)
                {
                    _shouldFollowFrequencies = false;
                    FollowStationFrequencies();
                }
            } while (_shouldRefreshAgain && _isStarted);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    void PublishStations()
    {
        try
        {
            foreach (var frequency in _frequenciesById.Values)
            {
                Unsubscribe(frequency);
            }

            var frequenciesById = new Dictionary<string, VSCSFrequency>(StringComparer.Ordinal);
            var snapshot = new List<RadioStation>();
            var isCoupled = Audio.GroupFrequencies;
            foreach (var frequency in Audio.VSCSFrequencies.ToArray())
            {
                if (frequency is null)
                {
                    continue;
                }

                var id = IdOf(frequency);
                if (frequenciesById.ContainsKey(id))
                {
                    continue;
                }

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
                    frequency.ReceivingCallsigns?.ToArray() ?? [],
                    frequency.Transmit && isCoupled));
            }

            _frequenciesById = frequenciesById;
            lock (_gate)
            {
                _snapshot = snapshot;
            }

            _bus.Publish(new RadioStationsChanged(snapshot));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot read the vatSys frequencies");
        }
    }

    void Subscribe(VSCSFrequency frequency)
    {
        frequency.ReceiveChanged += OnFrequencyChanged;
        frequency.TransmitChanged += OnTransmitChanged;
        frequency.ReceivingChanged += OnFrequencyChanged;
    }

    void Unsubscribe(VSCSFrequency frequency)
    {
        frequency.ReceiveChanged -= OnFrequencyChanged;
        frequency.TransmitChanged -= OnTransmitChanged;
        frequency.ReceivingChanged -= OnFrequencyChanged;
    }

    static string IdOf(VSCSFrequency frequency) => $"{frequency.Frequency}:{frequency.Name}";

    // One of the settings' additional frequencies: by its name and frequency, so those added before a reload are too
    bool IsAdditional(VSCSFrequency frequency) =>
        frequency.Name is { } name && _additional.TryGetValue(name, out var hz) && hz == frequency.Frequency;

    // The frequencies of stations on vatSys's VSCS now: not the additional ones
    List<VSCSFrequency> StationFrequencies() =>
        Audio.VSCSFrequencies.Where(f => f is not null && !IsAdditional(f)).ToList();

    // The frequency vatSys tells the network is the controller's: that of its first station frequency with TX on; with
    // none (an additional frequency transmitting alone), the current one while it is still one of theirs; else their
    // first. The additional frequencies take it as their alias, so the network keeps seeing it while they transmit.
    static uint PrimaryFrequency(IReadOnlyList<VSCSFrequency> stations, uint? current = null)
    {
        if (stations.FirstOrDefault(f => f.Transmit) is { } transmitting)
        {
            return NetworkFrequency(transmitting);
        }

        if (current is { } c && stations.Any(f => NetworkFrequency(f) == c))
        {
            return c;
        }

        return stations.FirstOrDefault() is { } first ? NetworkFrequency(first) : VatSysBridge.NoFrequency;
    }

    // As vatSys's GetFSDFrequency: the alias, if there is one
    static uint NetworkFrequency(VSCSFrequency frequency) =>
        frequency.AliasFrequency != VatSysBridge.NoFrequency ? frequency.AliasFrequency : frequency.Frequency;

    // The additional frequencies follow the transceiver sites and the primary frequency of the stations' frequencies.
    // With none left, they keep their sites. Call on vatSys's UI thread.
    void FollowStationFrequencies()
    {
        if (_additional.Count == 0 || !IsAdditionalSupported)
        {
            return;
        }

        try
        {
            var additional = Audio.VSCSFrequencies.Where(f => f is not null && IsAdditional(f)).ToList();
            if (additional.Count == 0)
            {
                return;
            }

            var stations = StationFrequencies();
            if (VatSysBridge.HasSites(stations))
            {
                var isMoved = false;
                foreach (var frequency in additional)
                {
                    isMoved |= VatSysBridge.ShareSites(frequency, stations);
                }

                if (isMoved)
                {
                    VatSysBridge.UpdateAfvFrequencies();
                    _logger.LogInformation("The additional frequencies moved to the transceiver sites of your frequencies");
                }
            }

            FollowPrimaryFrequency(additional, stations);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot keep the additional frequencies with your frequencies");
        }
    }

    // The network sees the controller's primary frequency for the additional frequencies (their alias). When that
    // changes, vatSys is told again of the TX of one transmitting, so that it tells the network. Call on vatSys's UI
    // thread.
    void FollowPrimaryFrequency(IReadOnlyList<VSCSFrequency> additional, IReadOnlyList<VSCSFrequency> stations)
    {
        foreach (var frequency in additional)
        {
            var alias = PrimaryFrequency(stations, frequency.AliasFrequency);
            if (alias == frequency.AliasFrequency)
            {
                continue;
            }

            VatSysBridge.SetAlias(frequency, alias);
            if (frequency.Transmit)
            {
                LogHandlerErrors(() => VatSysBridge.RaiseTransmitChanged(frequency));
            }
        }
    }

    // TX on these frequencies, and off on every other, as one change: vatSys tells Audio for VATSIM and the network only
    // the final state. Additional frequencies first take the primary as alias. Call on vatSys's UI thread.
    void SwitchTransmit(IReadOnlyCollection<VSCSFrequency> on)
    {
        var all = Audio.VSCSFrequencies.Where(f => f is not null).Distinct().ToList();
        var stations = StationFrequencies();
        foreach (var frequency in on.Where(IsAdditional))
        {
            VatSysBridge.SetAlias(frequency, PrimaryFrequency(stations, frequency.AliasFrequency));
        }

        // TX needs RX: a change of its own, before
        foreach (var frequency in on.Where(f => !f.Receive))
        {
            frequency.Receive = true;
        }

        LogHandlerErrors(() => VatSysBridge.SetTransmit(all.Select(f => (f, on.Contains(f))).ToList()));
        _logger.LogInformation(
            "TX on {Frequencies}, and off on every other frequency",
            on.Count == 0 ? "none" : string.Join(", ", on.Select(f => f.Name)));
    }

    void LogHandlerErrors(Action changeTransmit)
    {
        try
        {
            changeTransmit();
        }
        catch (AggregateException ex)
        {
            _logger.LogWarning(ex, "A handler of a frequency's TX failed");
        }
    }

    /// <summary>Stops following vatSys's frequencies. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_isStarted)
        {
            return;
        }

        // An old build must not leave the controller transmitting
        try
        {
            EndOwnTransmission();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot end the transmission");
        }

        // After transmitting on one frequency alone, the TX the controller had comes back at once, even if a PTT key is
        // down. Additional frequencies stay, as frequencies the controller added: the next start (a reload) takes them
        // on again.
        try
        {
            GiveBackTransmit();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot give back the TX after transmitting on one frequency alone");
        }

        // Cross-coupling as vatSys had it before the first start
        try
        {
            if (_originalCrossCoupling is { } original)
            {
                Audio.GroupFrequencies = original;
                _originalCrossCoupling = null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot put cross-coupling back as it was");
        }

        _isStarted = false;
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
