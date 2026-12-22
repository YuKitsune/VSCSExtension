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
/// vatSys's VSCS frequencies, through vatSys's public plugin API, with Guard and Unicom, and holding a Tx key.
/// Publishes <see cref="RadioStationsChanged"/>, <see cref="OwnTransmissionStarted"/> and
/// <see cref="OwnTransmissionEnded"/>.
/// </summary>
/// <remarks>
/// <para>
/// Guard and Unicom are offered for adding, as other stations (<see cref="StationSource.Other"/>). Added, they are vatSys
/// frequencies of their own (named GUARD and UNICOM), made by reflection (<see cref="VatSysBridge"/>), at the transceiver
/// sites of the controller's own frequencies, and never count toward vatSys's eight frequencies: the extension puts
/// frequencies on vatSys's VSCS itself, counting only the controller's own. Their alias is the controller's primary
/// frequency, so the network is never told the controller is on 121.500 or 122.800, and frequency text goes out on the
/// controller's own frequency. When the controller's frequencies or their TX change, Guard and Unicom follow their sites
/// and primary frequency; with none left, they go. When the extension stops, they stay, as frequencies the controller
/// added, and the next start takes them on.
/// </para>
/// <para>
/// Holding a Tx key follows <see cref="Core.Radio.HoldTransmit"/>, which switches TX on every frequency in one change,
/// and is told when the controller stops transmitting.
/// </para>
/// </remarks>
sealed class VatSysRadioProvider(IMessageBus bus, ILogger<VatSysRadioProvider> logger)
    : IRadioProvider, IStartable, IDisposable
{
    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot and _transmitting are read from any thread, under _gate.
    // _frequenciesById: every frequency on vatSys's VSCS, Guard and Unicom by their fixed IDs.
    Dictionary<string, VSCSFrequency> _frequenciesById = new();
    IReadOnlyList<RadioStation> _snapshot = [];
    bool _transmitting;
    bool _started;

    // Only on vatSys's UI thread: this pressed push to talk, and has not let go yet; a held Tx key keyed the radio
    bool _pushToTalk;
    bool _holdKeyed;

    // Holding a Tx key, and refreshing. Only used on vatSys's UI thread.
    readonly HoldTransmit _hold = new();
    Switchboard? _switchboard;
    bool _refreshing;
    bool _refreshAgain;
    bool _followSpecials;
    bool _removalQueued;

    // What this vatSys lacks for Guard and Unicom and holding a Tx key, or null
    static readonly Lazy<string?> SpecialsMissing = new(VatSysBridge.ValidateSpecialFrequencies);

    static bool SpecialsSupported => SpecialsMissing.Value is null;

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

        if (SpecialsMissing.Value is { } missing)
        {
            logger.LogWarning(
                "Guard, Unicom and holding a Tx key cannot work with vatSys {Version} ({Missing})",
                VatSysBridge.VatSysVersion,
                missing);
        }

        Refresh(followSpecials: true);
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

            // Guard and Unicom take the controller's frequency as alias first, so the network never sees theirs
            if (transmit && IsSpecial(frequency))
            {
                VatSysBridge.SetAlias(frequency, PrimaryFrequency(OwnFrequencies(), frequency.AliasFrequency));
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

            if (SpecialsSupported)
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

    // Connected as an observer: no TX on any frequency, and let go of push to talk and a held Tx key. Call on vatSys's UI
    // thread.
    void OnValidAtcChanged(object? sender, EventArgs e)
    {
        if (!Network.IsConnected || Network.ValidATC)
            return;

        try
        {
            ReleasePushToTalk();
            if (SpecialsSupported)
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

    public Task HoldTransmit(string stationId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            EnsureSpecialsSupported();
            _hold.Hold(Board, stationId);
            logger.LogInformation("Tx held on {Id}: transmitting there alone", stationId);
        });
    }

    public Task ReleaseTransmit(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            if (!SpecialsSupported || _hold.Held is not { } held)
                return;

            _hold.Release(Board);
            logger.LogInformation("Tx let go on {Id}", held);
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

    // A held Tx key keys the radio as push to talk does, apart from it: neither lets go of the other's transmission. Call
    // on vatSys's UI thread.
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
                EnsureSpecialsSupported();
                if (SpecialOnVscs(special) is null)
                {
                    AddSpecial(special);
                }
            });
        }

        return AddOwnStation(name, group);
    }

    async Task AddOwnStation(string name, bool group)
    {
        var lookUp = await VatSysThread.Run<Task<List<VSCSFrequency>>?>(() =>
        {
            // vatSys asks Audio for Voice for the station's frequencies, which needs the network
            if (!Network.IsConnected)
            {
                throw new InvalidOperationException("Connect to VATSIM to add frequencies");
            }

            if (!SpecialsSupported)
            {
                // As vatSys's own add frequency page does. The frequencies arrive through VSCSFrequenciesChanged.
                Audio.LoadFrequency(name, group);
                logger.LogInformation("Asked vatSys to add the frequencies of {Station} (group: {Group})", name, group);
                return null;
            }

            // vatSys's own look-up, as its add frequency page does; vatSys shows its own error if the station is not found
            return VatSysBridge.LookUpFrequencies(name, group);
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
        var withSites = found.Where(f => VatSysBridge.HasSites([f])).ToList();
        if (withSites.Count < found.Count)
        {
            Errors.Add(new Exception("No tranceivers exist"), "AFV");
        }

        var result = VatSysBridge.AddFrequencies(withSites, CountsTowardLimit);
        LogHandlerErrors(result.Errors, "Something told of vatSys's frequencies changing failed");
        if (result.TooMany.Count > 0)
        {
            Errors.Add(new Exception("Maximum number of frequencies " + VatSysBridge.MaxFrequencies), "VSCS");
        }

        logger.LogInformation(
            "Added the frequencies of {Station} (group: {Group}): {Added}; not added, as vatSys takes {Max} of your own: {TooMany}; without transceivers: {NoSites}",
            station,
            group,
            string.Join(", ", result.Added.Select(f => f.Name)),
            VatSysBridge.MaxFrequencies,
            string.Join(", ", result.TooMany.Select(f => f.Name)),
            found.Count - withSites.Count);
    }

    // What counts toward vatSys's 8 frequencies: the controller's own, not Guard and Unicom
    static bool CountsTowardLimit(VSCSFrequency frequency) => !IsSpecial(frequency);

    VSCSFrequency GetFrequency(string stationId)
    {
        return _frequenciesById.TryGetValue(stationId, out var frequency)
            ? frequency
            : throw new KeyNotFoundException($"vatSys has no frequency {stationId}");
    }

    // vatSys raises these on other threads too: it adds frequencies on a thread pool thread, and Audio for VATSIM sets
    // Receiving on its own. On the UI thread they run at once. Guard and Unicom follow the list of frequencies and their
    // TX, not who is transmitting on them, which changes most often.
    void OnFrequenciesChanged(object? sender, EventArgs e) => _ = VatSysThread.Run(() => Refresh(followSpecials: true));

    void OnTransmitChanged(object? sender, EventArgs e) => _ = VatSysThread.Run(() => Refresh(followSpecials: true));

    void OnFrequencyChanged(object? sender, EventArgs e) => _ = VatSysThread.Run(() => Refresh(followSpecials: false));

    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        bool transmitting;
        lock (_gate)
        {
            transmitting = Audio.Transmitting;
            if (transmitting != _transmitting)
            {
                if (transmitting) bus.Publish(new OwnTransmissionStarted());
                else bus.Publish(new OwnTransmissionEnded());
            }

            _transmitting = transmitting;
        }

        if (!SpecialsSupported)
            return;

        // vatSys's PTT keys change it on its input thread. A held Tx key hears of it on the UI thread, with whether the
        // controller was transmitting then: a short press may be over by the time it does.
        _ = VatSysThread.Run(() =>
        {
            if (!_started)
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

    // Call on vatSys's UI thread. Following Guard and Unicom changes vatSys's frequencies, which raises events that would
    // refresh again: the refresh runs again after this one instead, until nothing changes.
    void Refresh(bool followSpecials)
    {
        if (!_started)
            return;

        _followSpecials |= followSpecials;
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
                PublishStations();

                if (_followSpecials)
                {
                    _followSpecials = false;
                    FollowSpecials();
                }
            } while (_refreshAgain && _started);
        }
        finally
        {
            _refreshing = false;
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
            foreach (var frequency in Audio.VSCSFrequencies.ToArray())
            {
                if (frequency is null)
                    continue;

                var special = SpecialOf(frequency);
                var id = IdOf(frequency, special);
                if (frequenciesById.ContainsKey(id))
                    continue;

                frequenciesById.Add(id, frequency);
                Subscribe(frequency);
                // Shown by its position ID (SAN), not its callsign (SY-N_APP), as on the real console
                snapshot.Add(new RadioStation(
                    id,
                    special is { } s ? SpecialFrequencies.Name(s) : PositionIds.ForFrequency(frequency),
                    frequency.Frequency,
                    frequency.Receive,
                    frequency.Transmit,
                    frequency.Receiving,
                    frequency.ReceivingCallsigns?.ToArray() ?? [],
                    special));
            }

            _frequenciesById = frequenciesById;
            lock (_gate)
            {
                _snapshot = snapshot;
            }

            bus.Publish(new RadioStationsChanged(snapshot));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read the vatSys frequencies");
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

    // A frequency's ID: Guard's and Unicom's fixed ones, else its frequency and name
    static string IdOf(VSCSFrequency frequency, SpecialFrequency? special) =>
        special is { } s ? SpecialFrequencies.Id(s) : $"{frequency.Frequency}:{frequency.Name}";

    static string IdOf(VSCSFrequency frequency) => IdOf(frequency, SpecialOf(frequency));

    // Guard and Unicom are known by their names and frequencies, so those left by an earlier start of the extension are
    // taken on again
    static SpecialFrequency? SpecialOf(VSCSFrequency frequency) =>
        SpecialFrequencies.TryFind(frequency.Name, frequency.Frequency, out var special) ? special : null;

    static bool IsSpecial(VSCSFrequency frequency) => SpecialOf(frequency) is not null;

    // The controller's own frequencies on vatSys's VSCS now: not Guard or Unicom
    static List<VSCSFrequency> OwnFrequencies() =>
        Audio.VSCSFrequencies.Where(f => f is not null && !IsSpecial(f)).ToList();

    // Guard or Unicom, while on vatSys's VSCS
    static VSCSFrequency? SpecialOnVscs(SpecialFrequency special) =>
        Audio.VSCSFrequencies.FirstOrDefault(f => f is not null && SpecialOf(f) == special);

    static void EnsureSpecialsSupported()
    {
        if (!SpecialsSupported)
            throw new InvalidOperationException("This version of vatSys does not let the VSCS use Guard, Unicom or a held Tx key");
    }

    // Puts Guard or Unicom on vatSys's VSCS, not heard, at the controller's frequencies' transceiver sites. Call on
    // vatSys's UI thread.
    void AddSpecial(SpecialFrequency special)
    {
        var name = SpecialFrequencies.Name(special);
        var own = OwnFrequencies();
        if (!VatSysBridge.HasSites(own))
            throw new InvalidOperationException($"{name} uses the transceivers of your frequencies: add a frequency first");

        var frequency = VatSysBridge.NewSiteSharingFrequency(
            name, SpecialFrequencies.Hz(special), PrimaryFrequency(own), own);

        // Not counting toward vatSys's 8, as vatSys's own AddVSCSFrequency would count it
        var result = VatSysBridge.AddFrequencies([frequency], CountsTowardLimit);
        LogHandlerErrors(result.Errors, "Something told of vatSys's frequencies changing failed");
        if (SpecialOnVscs(special) is null)
            throw new InvalidOperationException($"vatSys did not add {name}");

        logger.LogInformation("Added {Name}", name);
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

        return own.FirstOrDefault() is { } first ? NetworkFrequency(first) : VatSysBridge.NoFrequency;
    }

    // As vatSys's GetFSDFrequency: the alias, if there is one
    static uint NetworkFrequency(VSCSFrequency frequency) =>
        frequency.AliasFrequency != VatSysBridge.NoFrequency ? frequency.AliasFrequency : frequency.Frequency;

    // Guard and Unicom follow the controller's frequencies' transceiver sites and primary frequency, and go with the
    // last of them. Call on vatSys's UI thread.
    void FollowSpecials()
    {
        if (!SpecialsSupported)
            return;

        try
        {
            var specials = SpecialFrequencies.All.Select(SpecialOnVscs).OfType<VSCSFrequency>().ToList();
            if (specials.Count == 0)
                return;

            var own = OwnFrequencies();
            if (!VatSysBridge.HasSites(own))
            {
                // Nothing left to hear them with
                QueueSpecialsRemoval();
                return;
            }

            var moved = false;
            foreach (var special in specials)
            {
                moved |= VatSysBridge.ShareSites(special, own);
            }

            if (moved)
            {
                VatSysBridge.UpdateAfvFrequencies();
                logger.LogInformation("Guard and Unicom moved to the transceiver sites of your frequencies");
            }

            FollowPrimaryFrequency(specials, own);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot keep Guard and Unicom with your frequencies");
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
                if (VatSysBridge.HasSites(OwnFrequencies()))
                    return;

                foreach (var special in SpecialFrequencies.All)
                {
                    if (SpecialOnVscs(special) is { } frequency)
                    {
                        Audio.RemoveFrequency(frequency);
                        logger.LogInformation("Removed {Name}", SpecialFrequencies.Name(special));
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Cannot remove Guard and Unicom");
            }
        });
    }

    // The network sees the controller's primary frequency for Guard and Unicom (their alias). When that changes, vatSys
    // is told again of the TX of one transmitting, so that it tells the network. Call on vatSys's UI thread.
    void FollowPrimaryFrequency(IReadOnlyList<VSCSFrequency> specials, IReadOnlyList<VSCSFrequency> own)
    {
        foreach (var special in specials)
        {
            var alias = PrimaryFrequency(own, special.AliasFrequency);
            if (alias == special.AliasFrequency)
                continue;

            VatSysBridge.SetAlias(special, alias);
            if (special.Transmit)
            {
                LogHandlerErrors(VatSysBridge.RaiseTransmitChanged(special), "A handler of a frequency's TX failed");
            }
        }
    }

    // HoldTransmit's one change: TX on these frequencies, and off on every other. Call on vatSys's UI thread.
    void SwitchTransmit(IReadOnlyCollection<string> frequencyIds)
    {
        // Everything is found before anything changes. Guard and Unicom first take the controller's frequency as alias.
        var all = Audio.VSCSFrequencies.Where(f => f is not null).Distinct().ToList();
        var on = frequencyIds
            .Select(id => all.FirstOrDefault(f => IdOf(f) == id) ?? throw new KeyNotFoundException($"vatSys has no frequency {id}"))
            .ToList();
        var own = OwnFrequencies();
        foreach (var special in on.Where(IsSpecial))
        {
            VatSysBridge.SetAlias(special, PrimaryFrequency(own, special.AliasFrequency));
        }

        // TX needs RX: a change of its own, before
        foreach (var frequency in on.Where(f => !f.Receive))
        {
            frequency.Receive = true;
        }

        var changes = all.Select(f => (f, on.Contains(f))).ToList();
        LogHandlerErrors(VatSysBridge.SetTransmit(changes), "A handler of a frequency's TX failed");
        logger.LogInformation(
            "TX on {Frequencies}, and off on every other frequency",
            on.Count == 0 ? "none" : string.Join(", ", on.Select(f => f.Name)));
    }

    void LogHandlerErrors(IReadOnlyList<Exception> errors, string message)
    {
        foreach (var error in errors)
        {
            logger.LogWarning(error, message);
        }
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

        // A held Tx key lets go and the TX the controller had comes back at once. Guard and Unicom stay, as frequencies
        // the controller added: the next start (a reload) takes them on again.
        if (SpecialsSupported)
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

    /// <summary>vatSys's VSCS as <see cref="Core.Radio.HoldTransmit"/> switches it. Use on vatSys's UI thread only.</summary>
    sealed class Switchboard(VatSysRadioProvider provider) : IRadioSwitchboard
    {
        public IReadOnlyList<string> Frequencies =>
            Audio.VSCSFrequencies.Where(f => f is not null).Select(IdOf).Distinct().ToList();

        public bool Transmits(string frequencyId) =>
            Audio.VSCSFrequencies.FirstOrDefault(f => f is not null && IdOf(f) == frequencyId) is { Transmit: true };

        public bool Transmitting => Audio.Transmitting;

        public string? CannotTransmit => CannotKey();

        public void SwitchTransmit(IReadOnlyCollection<string> frequencyIds) => provider.SwitchTransmit(frequencyIds);

        public void SetKeyed(bool keyed) => provider.SetHoldKeyed(keyed);
    }
}
