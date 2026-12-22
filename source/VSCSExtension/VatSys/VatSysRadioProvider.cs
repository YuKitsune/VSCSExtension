using System.Reflection;
using GeoVR.Shared;
using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Radio;
using VSCSExtension.VatSys.Hooks;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's VSCS frequencies, through vatSys's public plugin API, Guard and Unicom, and holding a Tx key.
/// </summary>
/// <remarks>
/// Guard and Unicom are offered for adding, as other stations (<see cref="StationSource.Other"/>). Added, they are vatSys
/// frequencies of their own (named GUARD and UNICOM), made by reflection (<see cref="SpecialFrequencyInternals"/>), at
/// the transceiver sites of the controller's own frequencies, and never count toward vatSys's eight frequencies: the
/// extension puts frequencies on vatSys's VSCS itself, counting only the controller's own. Their alias is the
/// controller's primary frequency, so the network is never told the controller is on 121.500 or 122.800, and no
/// frequency text goes out on them. Otherwise they are frequencies like the others. Holding a Tx key follows
/// <see cref="HoldTransmit"/>, which switches TX on every frequency in one change.
/// </remarks>
sealed class VatSysRadioProvider(ILogger<VatSysRadioProvider> logger) : IRadioProvider, IDisposable
{
    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot and _transmitting are read from any thread, under _gate.
    // _frequenciesById: every frequency on vatSys's VSCS, Guard and Unicom by their fixed IDs; _subscribed: the same.
    Dictionary<string, VSCSFrequency> _frequenciesById = new();
    List<VSCSFrequency> _subscribed = [];
    IReadOnlyList<RadioStation> _snapshot = [];
    bool _transmitting;
    bool _started;

    // Only on vatSys's UI thread: this pressed push to talk, and has not let go yet; a held Tx key keyed the radio
    bool _pushToTalk;
    bool _holdKeyed;

    // Holding a Tx key, and Guard and Unicom. Only used on vatSys's UI thread.
    readonly HoldTransmit _hold = new();
    Switchboard? _switchboard;
    bool _refreshing;
    bool _refreshAgain;
    bool _removalQueued;

    // What this vatSys lacks for Guard and Unicom and holding a Tx key, or null
    static readonly Lazy<string?> InternalsMissing = new(SpecialFrequencyInternals.Missing);

    Switchboard Board => _switchboard ??= new Switchboard(this);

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

        if (InternalsMissing.Value is { } missing)
        {
            logger.LogWarning(
                "This vatSys lacks what Guard and Unicom and holding a Tx key need ({Missing}): they are not available",
                missing);
        }

        Refresh();
        OnTransmittingChanged(null, EventArgs.Empty);

        // Cross-coupling is always on, whatever vatSys started with
        try
        {
            TurnOnCrossCoupling();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot turn on cross-coupling");
        }
    }

    // vatSys's cross-coupling is Audio.GroupFrequencies (the Group key of its VSCS setup page): while it is on, vatSys
    // tells Audio for Voice to cross-couple the transceivers of the frequencies with TX on, so what is said on one goes
    // out on all of them. Call on vatSys's UI thread.
    void TurnOnCrossCoupling()
    {
        Audio.GroupFrequencies = true;
        logger.LogInformation("Cross-coupling is {State}", Audio.GroupFrequencies ? "on" : "off");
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
    // sectors' and its controller info's, then the controller's own callsign, each with its frequency from AFV. Then the
    // profile's other sectors, by position ID, with their frequencies from Sectors.xml. Then Guard and Unicom. Stations
    // already on the VSCS are left out.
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
                logger.LogWarning(ex, "Cannot read the stations' frequencies from AFV");
            }
        }

        // Position IDs, and the rest of the profile's sectors (Sectors.xml) with their own frequencies, are read on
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

            var offered = new HashSet<string>(own, StringComparer.OrdinalIgnoreCase);
            options.AddRange(PositionIds.All()
                .Where(s => s.Frequency > 0 && !offered.Contains(s.Callsign) && !loaded.Contains(s.Callsign))
                .GroupBy(s => s.Callsign, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(s => s.PositionId ?? s.Callsign, StringComparer.OrdinalIgnoreCase)
                .Select(s => new StationOption(s.Callsign, s.PositionId, s.Frequency, StationSource.Profile)));

            if (InternalsMissing.Value is null)
            {
                options.AddRange(SpecialFrequencies.All
                    .Where(special => !loaded.Contains(SpecialFrequencies.Name(special)))
                    .Select(special => new StationOption(
                        SpecialFrequencies.Name(special),
                        null,
                        SpecialFrequencies.Hz(special),
                        StationSource.Other)));
            }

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
            if (InternalsMissing.Value is null)
            {
                _hold.Release(Board);
            }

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
        if (Audio.Transmitting && !_holdKeyed)
        {
            SetTransmitting.Value?.Invoke(false);
        }
    }

    public Task HoldTransmit(string stationId, bool held, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            if (InternalsMissing.Value is not null)
                throw new InvalidOperationException("This version of vatSys does not let the VSCS hold a Tx key");

            if (held)
            {
                _hold.Press(Board, stationId);
                logger.LogInformation("Tx held on {Id}: transmitting there alone", stationId);
            }
            else if (_hold.Held is { } heldId)
            {
                _hold.Release(Board);
                logger.LogInformation("Tx let go on {Id}", heldId);
            }
        });
    }

    // Why the controller cannot key the radio now, or null. Call on vatSys's UI thread.
    static string? CannotKey()
    {
        if (!Network.IsConnected)
            return "Connect to VATSIM to transmit";

        if (!Network.ValidATC)
            return "Observers cannot transmit";

        return SetTransmitting.Value is null ? "This version of vatSys does not let the VSCS transmit" : null;
    }

    // A held Tx key keys the radio as push to talk does, apart from it. Call on vatSys's UI thread.
    void SetHoldKeyed(bool keyed)
    {
        var setTransmitting = SetTransmitting.Value
            ?? throw new InvalidOperationException("This version of vatSys does not let the VSCS transmit");
        if (keyed)
        {
            setTransmitting(true);
            _holdKeyed = true;
            return;
        }

        if (!_holdKeyed)
            return;

        _holdKeyed = false;
        if (Audio.Transmitting && !_pushToTalk)
        {
            setTransmitting(false);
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

        if (SpecialFrequencies.TryParseName(name, out var special))
        {
            return VatSysThread.Run(() =>
            {
                EnsureSpecials();
                if (SpecialOnVscs(special) is null)
                {
                    AddSpecial(special, PrimaryFrequency(OwnFrequencies()));
                }
            });
        }

        return AddStationAsync(name, group);
    }

    async Task AddStationAsync(string name, bool group)
    {
        var lookUp = await VatSysThread.Run<Task<List<VSCSFrequency>>?>(() =>
        {
            // vatSys asks Audio for Voice for the station's frequencies, which needs the network
            if (!Network.IsConnected)
            {
                throw new InvalidOperationException("Connect to VATSIM to add frequencies");
            }

            if (InternalsMissing.Value is not null)
            {
                // As vatSys's own add frequency page does. The frequencies arrive through VSCSFrequenciesChanged.
                Audio.LoadFrequency(name, group);
                logger.LogInformation("Asked vatSys to add the frequencies of {Station} (group: {Group})", name, group);
                return null;
            }

            // vatSys's own look-up, as its add frequency page does; vatSys shows its own error if the station is not found
            return SpecialFrequencyInternals.LookUp(name, group);
        }).ConfigureAwait(false);

        if (lookUp is null)
            return;

        var found = await lookUp.ConfigureAwait(false) ?? [];
        await VatSysThread.Run(() => AddOwn(name, group, found)).ConfigureAwait(false);
    }

    // Puts the controller's own frequencies on vatSys's VSCS as vatSys's add frequency page does (AddVSCSFrequency), with
    // its errors, but with only the controller's own counting toward its 8: not Guard and Unicom. Call on vatSys's UI
    // thread.
    void AddOwn(string station, bool group, IReadOnlyList<VSCSFrequency> found)
    {
        var withSites = found.Where(f => SpecialFrequencyInternals.GetSites(f).Count > 0).ToList();
        if (withSites.Count < found.Count)
        {
            Errors.Add(new Exception("No tranceivers exist"), "AFV");
        }

        var (added, tooMany, errors) = SpecialFrequencyInternals.Add(withSites, CountsTowardLimit);
        foreach (var error in errors)
        {
            logger.LogWarning(error, "Something told of vatSys's frequencies changing failed");
        }

        if (tooMany.Count > 0)
        {
            Errors.Add(new Exception("Maximum number of frequencies " + SpecialFrequencyInternals.MaxFrequencies), "VSCS");
        }

        logger.LogInformation(
            "Added the frequencies of {Station} (group: {Group}): {Added}; not added, as vatSys takes {Max} of your own: {TooMany}; without transceivers: {NoSites}",
            station,
            group,
            string.Join(", ", added.Select(f => f.Name)),
            SpecialFrequencyInternals.MaxFrequencies,
            string.Join(", ", tooMany.Select(f => f.Name)),
            found.Count - withSites.Count);
    }

    // What counts toward vatSys's 8 frequencies: the controller's own, not Guard and Unicom
    static bool CountsTowardLimit(VSCSFrequency frequency) => !IsSpecial(frequency, out _);

    VSCSFrequency GetFrequency(string stationId)
    {
        return _frequenciesById.TryGetValue(stationId, out var frequency)
            ? frequency
            : throw new KeyNotFoundException($"vatSys has no frequency {stationId}");
    }

    // vatSys raises these on other threads too: it adds frequencies on a thread pool thread, and Audio for VATSIM sets
    // Receiving on its own. Guard and Unicom must only be switched on the UI thread.
    void OnFrequenciesChanged(object? sender, EventArgs e) => _ = VatSysThread.Run(Refresh);

    void OnFrequencyChanged(object? sender, EventArgs e) => _ = VatSysThread.Run(Refresh);

    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        bool transmitting;
        lock (_gate)
        {
            _transmitting = transmitting = Audio.Transmitting;
        }

        TransmittingChanged?.Invoke(this, EventArgs.Empty);

        // vatSys's PTT keys change it on its input thread. A held Tx key hears of it on the UI thread, with whether the
        // controller was transmitting then: a short press may be over by the time it does.
        _ = VatSysThread.Run(() =>
        {
            if (!_started || InternalsMissing.Value is not null)
                return;

            try
            {
                _hold.TransmittingChanged(Board, transmitting);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Cannot give back the TX after a held Tx key");
            }
        });
    }

    // Call on vatSys's UI thread. A change made while refreshing (Guard and Unicom following the controller's frequencies) raises events
    // that would refresh again: the refresh runs again after this one instead, until nothing changes.
    void Refresh()
    {
        if (!_started)
            return;

        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                RefreshOnce();
            } while (_refreshAgain && _started);
        }
        finally
        {
            _refreshing = false;
        }
    }

    void RefreshOnce()
    {
        try
        {
            foreach (var frequency in _subscribed)
            {
                Unsubscribe(frequency);
            }

            var frequenciesById = new Dictionary<string, VSCSFrequency>(StringComparer.Ordinal);
            var subscribed = new List<VSCSFrequency>();
            var snapshot = new List<RadioStation>();
            foreach (var frequency in Audio.VSCSFrequencies.ToArray())
            {
                if (frequency is null)
                    continue;

                var id = AnyIdOf(frequency);
                if (frequenciesById.ContainsKey(id))
                    continue;

                frequenciesById.Add(id, frequency);
                Subscribe(frequency);
                subscribed.Add(frequency);
                var special = IsSpecial(frequency, out var s) ? s : (SpecialFrequency?)null;
                // Shown by its position ID (SAN), not its callsign (SY-N_APP), as on the real console
                snapshot.Add(new RadioStation(
                    id,
                    special is { } guardOrUnicom ? SpecialFrequencies.Name(guardOrUnicom) : PositionIds.ForFrequency(frequency),
                    frequency.Frequency,
                    frequency.Receive,
                    frequency.Transmit,
                    frequency.Receiving,
                    frequency.ReceivingCallsigns?.ToArray() ?? [],
                    special));
            }

            _frequenciesById = frequenciesById;
            _subscribed = subscribed;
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
        KeepSpecials();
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

    static string IdOf(VSCSFrequency frequency) => $"{frequency.Frequency}:{frequency.Name}";

    // Guard and Unicom are known by their names and frequencies, so those left by an earlier start of the extension
    // (which should have taken them away) are taken on again
    static bool IsSpecial(VSCSFrequency frequency, out SpecialFrequency special)
    {
        foreach (var candidate in SpecialFrequencies.All)
        {
            if (frequency.Name == SpecialFrequencies.Name(candidate)
                && frequency.Frequency == SpecialFrequencies.Hz(candidate))
            {
                special = candidate;
                return true;
            }
        }

        special = default;
        return false;
    }

    // The controller's own frequencies on vatSys's VSCS now: not Guard or Unicom
    static List<VSCSFrequency> OwnFrequencies() =>
        Audio.VSCSFrequencies.Where(f => f is not null && !IsSpecial(f, out _)).ToList();

    // Guard or Unicom, while on vatSys's VSCS
    static VSCSFrequency? SpecialOnVscs(SpecialFrequency special) =>
        Audio.VSCSFrequencies.FirstOrDefault(f => f is not null && IsSpecial(f, out var s) && s == special);

    static void EnsureSpecials()
    {
        if (InternalsMissing.Value is not null)
            throw new InvalidOperationException("This version of vatSys does not let the VSCS use Guard and Unicom");
    }

    // Puts Guard or Unicom on vatSys's VSCS, not heard, at the controller's frequencies' transceiver sites. Call on
    // vatSys's UI thread.
    VSCSFrequency AddSpecial(SpecialFrequency special, uint alias)
    {
        var name = SpecialFrequencies.Name(special);
        var sites = Sites(OwnFrequencies());
        if (sites.Count == 0)
            throw new InvalidOperationException($"{name} uses the transceivers of your frequencies: add a frequency first");

        var frequency = SpecialFrequencyInternals.NewFrequency(name, SpecialFrequencies.Hz(special), alias);
        SpecialFrequencyInternals.SetSites(frequency, sites);

        // Not counting toward vatSys's 8, as vatSys's own AddVSCSFrequency would count it
        var (_, _, errors) = SpecialFrequencyInternals.Add([frequency], CountsTowardLimit);
        foreach (var error in errors)
        {
            logger.LogWarning(error, "Something told of vatSys's frequencies changing failed");
        }
        var added = SpecialOnVscs(special) ?? throw new InvalidOperationException($"vatSys did not add {name}");
        logger.LogInformation("Added {Name} at {Sites} transceiver sites", name, sites.Count);
        return added;
    }

    // The frequency vatSys tells the network is the controller's: that of its first frequency with TX on; with none
    // (Guard or Unicom transmitting alone), the current one while it is still the controller's; else its first. Guard
    // and Unicom take it as their alias, so the network keeps seeing it while they transmit.
    static uint PrimaryFrequency(IReadOnlyList<VSCSFrequency> own, uint? current = null)
    {
        if (own.FirstOrDefault(f => f.Transmit) is { } transmitting)
            return NetworkFrequency(transmitting);

        if (current is { } c && own.Any(f => NetworkFrequency(f) == c))
            return c;

        return own.FirstOrDefault() is { } first ? NetworkFrequency(first) : SpecialFrequencyInternals.NoFrequency;
    }

    // As vatSys's GetFSDFrequency: the alias, if there is one
    static uint NetworkFrequency(VSCSFrequency frequency) =>
        frequency.AliasFrequency != SpecialFrequencyInternals.NoFrequency ? frequency.AliasFrequency : frequency.Frequency;

    // Every transceiver site of the frequencies, once each
    static IReadOnlyList<StationTransceiverDto> Sites(IEnumerable<VSCSFrequency> frequencies)
    {
        if (InternalsMissing.Value is not null)
            return [];

        var sites = new List<StationTransceiverDto>();
        var seen = new HashSet<(double, double, double, double)>();
        foreach (var frequency in frequencies)
        {
            foreach (var site in SpecialFrequencyInternals.GetSites(frequency))
            {
                if (site is null || !seen.Add(SiteKey(site)))
                    continue;

                sites.Add(new StationTransceiverDto
                {
                    ID = site.ID,
                    Name = site.Name,
                    LatDeg = site.LatDeg,
                    LonDeg = site.LonDeg,
                    HeightMslM = site.HeightMslM,
                    HeightAglM = site.HeightAglM
                });
            }
        }

        return sites;
    }

    static (double, double, double, double) SiteKey(StationTransceiverDto site) => (
        Math.Round(site.LatDeg, 6),
        Math.Round(site.LonDeg, 6),
        Math.Round(site.HeightMslM, 1),
        Math.Round(site.HeightAglM, 1));

    // After every refresh: Guard and Unicom follow the controller's frequencies' transceiver sites and primary
    // frequency. Call on vatSys's UI thread.
    void KeepSpecials()
    {
        if (InternalsMissing.Value is not null)
            return;

        try
        {
            var specials = SpecialFrequencies.All.Select(SpecialOnVscs).OfType<VSCSFrequency>().ToList();
            if (specials.Count > 0)
            {
                var sites = Sites(OwnFrequencies());
                if (sites.Count == 0)
                {
                    // Nothing left to hear them with
                    QueueSpecialsRemoval();
                }
                else
                {
                    var changed = false;
                    foreach (var special in specials)
                    {
                        if (!SpecialFrequencyInternals.GetSites(special).Select(SiteKey).SequenceEqual(sites.Select(SiteKey)))
                        {
                            SpecialFrequencyInternals.SetSites(special, sites);
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        SpecialFrequencyInternals.UpdateFrequencies();
                        logger.LogInformation("Guard and Unicom are at {Sites} transceiver sites now", sites.Count);
                    }

                    KeepAliases(specials);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot keep Guard and Unicom");
        }
    }

    // Not while vatSys is raising its event for the last frequency's removal: after it
    void QueueSpecialsRemoval()
    {
        if (_removalQueued)
            return;

        _removalQueued = true;
        MMI.InvokeOnGUI(() =>
        {
            _removalQueued = false;
            if (!_started)
                return;

            try
            {
                if (Sites(OwnFrequencies()).Count == 0)
                {
                    RemoveSpecials();
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Cannot remove Guard and Unicom");
            }
        });
    }

    // Call on vatSys's UI thread
    void RemoveSpecials()
    {
        foreach (var special in SpecialFrequencies.All)
        {
            if (SpecialOnVscs(special) is { } frequency)
            {
                Audio.RemoveFrequency(frequency);
                logger.LogInformation("Removed {Name}", SpecialFrequencies.Name(special));
            }
        }
    }

    // The network sees the controller's primary frequency for Guard and Unicom (their alias). When that changes, vatSys
    // is told again of the TX of one transmitting, so that it tells the network. Call on vatSys's UI thread.
    void KeepAliases(IReadOnlyList<VSCSFrequency> specials)
    {
        var own = OwnFrequencies();
        foreach (var special in specials)
        {
            var alias = PrimaryFrequency(own, special.AliasFrequency);
            if (alias == special.AliasFrequency)
                continue;

            SpecialFrequencyInternals.SetAlias(special, alias);
            if (special.Transmit)
            {
                foreach (var error in SpecialFrequencyInternals.RaiseTransmitChanged(special))
                {
                    logger.LogError(error, "A handler of a frequency's TX failed");
                }
            }
        }
    }

    // HoldTransmit's one change: TX on these frequencies, and off on every other. Call on vatSys's UI thread.
    void SwitchTransmit(IReadOnlyCollection<string> frequencyIds)
    {
        // Everything is found before anything changes. Guard and Unicom first take the controller's frequency as alias.
        var all = Audio.VSCSFrequencies.Where(f => f is not null).Distinct().ToList();
        var on = frequencyIds
            .Select(id => all.FirstOrDefault(f => AnyIdOf(f) == id) ?? throw new KeyNotFoundException($"vatSys has no frequency {id}"))
            .ToList();
        var own = OwnFrequencies();
        foreach (var special in on.Where(f => IsSpecial(f, out _)))
        {
            SpecialFrequencyInternals.SetAlias(special, PrimaryFrequency(own, special.AliasFrequency));
        }

        // TX needs RX: a change of its own, before
        foreach (var frequency in on.Where(f => !f.Receive))
        {
            frequency.Receive = true;
        }

        var changes = all.Select(f => (f, on.Contains(f))).ToList();
        foreach (var error in SpecialFrequencyInternals.SetTransmit(changes))
        {
            logger.LogError(error, "A handler of a frequency's TX failed");
        }

        logger.LogInformation(
            "TX on {Frequencies}, and off on every other frequency",
            on.Count == 0 ? "none" : string.Join(", ", on.Select(f => f.Name)));
    }

    /// <summary>Stops following vatSys's frequencies. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
            return;

        // An old build must not leave the controller transmitting
        try
        {
            ReleasePushToTalk();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot release push to talk");
        }

        // A held Tx key lets go and the TX the controller had comes back. Guard and Unicom stay, as frequencies the
        // controller added: the next start (a reload) takes them on again.
        if (InternalsMissing.Value is null)
        {
            try
            {
                _hold.Stop(Board);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Cannot let go of a held Tx key");
            }
        }

        _started = false;
        Audio.VSCSFrequenciesChanged -= OnFrequenciesChanged;
        Audio.TransmittingChanged -= OnTransmittingChanged;
        Network.ValidATCChanged -= OnValidAtcChanged;
        Network.Connected -= OnValidAtcChanged;

        foreach (var frequency in _subscribed)
        {
            Unsubscribe(frequency);
        }

        _subscribed = [];
        _frequenciesById.Clear();
    }

    // StopAsync normally stops the provider first, on the UI thread
    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }

    // A frequency's ID: Guard's and Unicom's fixed ones, else IdOf
    static string AnyIdOf(VSCSFrequency frequency) =>
        IsSpecial(frequency, out var special) ? SpecialFrequencies.Id(special) : IdOf(frequency);

    /// <summary>vatSys's VSCS as <see cref="HoldTransmit"/> switches it. Use on vatSys's UI thread only.</summary>
    sealed class Switchboard(VatSysRadioProvider provider) : IRadioSwitchboard
    {
        public IReadOnlyList<string> Frequencies =>
            Audio.VSCSFrequencies.Where(f => f is not null).Select(AnyIdOf).Distinct().ToList();

        public bool Transmits(string frequencyId) =>
            Audio.VSCSFrequencies.FirstOrDefault(f => f is not null && AnyIdOf(f) == frequencyId) is { Transmit: true };

        public bool Transmitting => Audio.Transmitting;

        public string? CannotTransmit => CannotKey();

        public void SwitchTransmit(IReadOnlyCollection<string> frequencyIds) => provider.SwitchTransmit(frequencyIds);

        public void SetKeyed(bool keyed) => provider.SetHoldKeyed(keyed);
    }
}
