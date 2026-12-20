using System.IO;
using System.Xml.Serialization;
using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.VatSys;
using VatSysExtensions.Core;
using VSCSExtension.Core;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.SayAgain;
using VSCSExtension.Media;
using VSCSExtension.VatSys.Hooks;
using VSCSExtension.VatSys.Input;

namespace VSCSExtension.SayAgain;

/// <summary>
/// Say Again's vatSys side: hooks vatSys's frequency and line audio, the microphone, the replay keybinds, handoffs and
/// Request Break into the <see cref="SayAgainService"/>, and tells it what vatSys is doing.
/// </summary>
/// <remarks>
/// Each part is optional: if vatSys has changed so that one part cannot work, that part is switched off with an error,
/// and the rest carries on. <see cref="Stop"/> undoes everything, so that a reloaded build of the extension can start
/// again cleanly.
/// </remarks>
sealed class VatSysSayAgain : ISayAgainRadio
{
    // The standalone Say Again plugin claims this when it loads, so that only one copy records and replays
    const string LoadedFromKey = "AFVReplay.LoadedFrom";
    static readonly TimeSpan HookInterval = TimeSpan.FromMilliseconds(500);
    static readonly TimeSpan LineInterval = TimeSpan.FromMilliseconds(250);

    readonly ExtensionSettings _settings;
    readonly ILogger _logger;
    readonly IErrorWindow _errorWindow;
    readonly Stack<Action> _stopActions = new();
    AudioHook? _hook;
    CoordHook? _coordHook;
    MicHook? _micHook;
    bool _requestBreak;
    volatile SelectedPilot? _selectedPilot;

    public VatSysSayAgain(ExtensionSettings settings, ILogger<VatSysSayAgain> logger, IErrorWindow errorWindow)
    {
        _settings = settings;
        _logger = logger;
        _errorWindow = errorWindow;
        Service = new SayAgainService(LoadSettings(), this, new VatSysAlertOutput(), VatSysThread.Run, SaveSettings);
    }

    public SayAgainService Service { get; }

    /// <summary>Starts Say Again. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        ExtensionLog.Logger = _logger;
        ExtensionLog.ShowError = message => _ = VatSysThread.Run(() => _errorWindow.Show(message));
        _stopActions.Push(() =>
        {
            ExtensionLog.ShowError = null;
            ExtensionLog.Logger = null;
        });

        // The service is disposed last: it wipes every call
        _stopActions.Push(Service.Dispose);

        try
        {
            if (!ClaimSayAgain()) return;

            var missing = VatSysBridge.Validate();
            if (missing is not null)
            {
                Service.Disable($"vatSys {VatSysBridge.VatSysVersion} is not supported");
                ExtensionLog.UserError(
                    $"Say Again is off: vatSys {VatSysBridge.VatSysVersion} has changed inside ({missing}). Check for an update to the VSCS Extension.");
                return;
            }

            StartFrequency();
            StartCoord();
            StartMicrophone();
            StartMedia();
            StartHandoffAlert();
            StartRequestBreak();
            StartKeybinds();
            StartSelectedPilot();
            Service.Start();
        }
        catch (Exception ex)
        {
            Service.Disable("failed to start");
            ExtensionLog.UserError("Say Again failed to start and is off.", ex);
        }
    }

    /// <summary>Stops Say Again and undoes everything <see cref="Start"/> did. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        while (_stopActions.Count > 0)
        {
            try
            {
                _stopActions.Pop()();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Say Again: could not undo a part of the start");
            }
        }
    }

    /// <summary>
    /// The standalone Say Again plugin records and replays the same calls, so only one of them may run. Returns false
    /// if the plugin is running; otherwise claims Say Again, so that the plugin turns itself off if it loads later.
    /// </summary>
    bool ClaimSayAgain()
    {
        var here = typeof(VatSysSayAgain).Assembly.Location;
        if (string.IsNullOrEmpty(here)) here = Extension.Name;

        var first = AppDomain.CurrentDomain.GetData(LoadedFromKey) as string;
        var pluginLoaded = AppDomain.CurrentDomain.GetAssemblies()
            .Any(a => string.Equals(a.GetName().Name, "AFVReplay", StringComparison.OrdinalIgnoreCase));
        if (pluginLoaded || (first is not null && !string.Equals(first, here, StringComparison.OrdinalIgnoreCase)))
        {
            Service.Disable("the Say Again plugin is installed");
            ExtensionLog.UserError(
                "The Say Again plugin is installed as well as the VSCS Extension, which now includes Say Again. So that calls " +
                "are not recorded and replayed twice, Say Again in the VSCS is off. Remove the Say Again plugin from your " +
                "Plugins folder to use the one in the VSCS.");
            return false;
        }

        AppDomain.CurrentDomain.SetData(LoadedFromKey, here);
        _stopActions.Push(() =>
        {
            if (AppDomain.CurrentDomain.GetData(LoadedFromKey) as string == here)
            {
                AppDomain.CurrentDomain.SetData(LoadedFromKey, null);
            }
        });
        return true;
    }

    void StartFrequency()
    {
        _hook = new AudioHook(
            VatSysBridge.GetSoundcardSampleProvider,
            Service.Store,
            Service.Finalizer,
            Service.Player,
            isTransmitting: () => Audio.Transmitting,
            ownCallsign: () => Network.Callsign);
        _hook.RxStarted += OnRxStarted;
        _hook.OverYou += OnOverYou;
        _hook.Start(HookInterval);
        _stopActions.Push(() =>
        {
            _hook.RxStarted -= OnRxStarted;
            _hook.OverYou -= OnOverYou;
            _hook.Dispose();
            _hook = null;
        });

        Audio.TransmittingChanged += OnTransmittingChanged;
        _stopActions.Push(() => Audio.TransmittingChanged -= OnTransmittingChanged);

        // Privacy: nothing survives a disconnect
        AFV.Disconnected += OnAfvDisconnected;
        _stopActions.Push(() => AFV.Disconnected -= OnAfvDisconnected);
        Network.Disconnected += OnNetworkDisconnected;
        _stopActions.Push(() => Network.Disconnected -= OnNetworkDisconnected);
    }

    void StartCoord()
    {
        var missing = VatSysBridge.ValidateCoord();
        if (missing is not null)
        {
            Service.DisableCoord(missing);
            ExtensionLog.UserError(
                $"Say Again: line calls cannot be replayed with vatSys {VatSysBridge.VatSysVersion} ({missing}). Frequency replay still works.");
            return;
        }

        Service.EnableCoord();
        var hook = new CoordHook(VatSysBridge.GetMumble, Service.CoordRecorder!, Service.CoordPlayer, Service.CoordStore, Service.CoordConversation!.Tick);
        hook.Start(LineInterval);
        _coordHook = hook;
        _stopActions.Push(() =>
        {
            hook.Dispose();
            _coordHook = null;
        });
    }

    void StartMicrophone()
    {
        var missing = VatSysBridge.ValidateMic();
        if (missing is not null)
        {
            ExtensionLog.UserError(
                $"Say Again: your own voice cannot be recorded with vatSys {VatSysBridge.VatSysVersion} ({missing}). Calls you receive still are.");
            return;
        }

        Service.EnableOwnTransmissions();
        // Without line calls, your side of a line call has nowhere to go: a recorder that drops it
        var coord = Service.CoordRecorder ?? new CoordRecorder(r => Array.Clear(r.Pcm, 0, r.Length), null);
        var hook = new MicHook(VatSysBridge.GetAfvInputMix, VatSysBridge.GetMumble, Service.OwnTx!, coord, () => Network.Callsign);
        hook.Start(LineInterval);
        _micHook = hook;
        _stopActions.Push(() =>
        {
            hook.Dispose();
            _micHook = null;
        });
    }

    // Pause Media and Duck Discord
    void StartMedia()
    {
        try
        {
            var media = new WindowsMedia();
            Service.EnableMediaPause(media);
            // After the service has resumed what it paused (it is disposed after this runs)
            _stopActions.Push(() => media.Flush(TimeSpan.FromSeconds(2)));
        }
        catch (Exception ex)
        {
            ExtensionLog.Warn("Pause Media unavailable: " + ex.GetType().Name);
        }

        try
        {
            Service.EnableDiscordDuck(new WindowsAppVolume());
            ExtensionLog.Info("Duck Discord ready");
        }
        catch (Exception ex)
        {
            ExtensionLog.UserError("Say Again: Duck Discord is unavailable. Everything else still works.", ex);
        }
    }

    void StartHandoffAlert()
    {
        try
        {
            var handoff = new HandoffMonitor(Service.Alerts, () => Service.Settings.HandoffAlert, () => Service.Settings.HandoffRepeat());
            handoff.Start();
            _stopActions.Push(handoff.Dispose);
        }
        catch (Exception ex)
        {
            ExtensionLog.UserError("Say Again: handoff alerts are unavailable. Everything else still works.", ex);
        }
    }

    void StartRequestBreak()
    {
        var missing = VatSysBridge.ValidateRequestBreak();
        if (missing is not null)
        {
            // AFK still keeps your calls; it just cannot request a break
            ExtensionLog.UserError(
                $"Say Again: AFK cannot turn on Request Break with vatSys {VatSysBridge.VatSysVersion} ({missing}). It still keeps your calls.");
            return;
        }

        _requestBreak = true;
        _stopActions.Push(() => _requestBreak = false);
    }

    // Replay Last and Replay Coord, set in vatSys's Keyboard window
    void StartKeybinds()
    {
        var replay = new InputPoller(() => VatSysBridge.MainForm, Service.PressSayAgain);
        replay.SetBinding(Service.Settings.ReplayBinding);
        replay.Start();
        _stopActions.Push(replay.Dispose);

        var coord = new InputPoller(() => VatSysBridge.MainForm, Service.PressReplayCoord);
        coord.SetBinding(Service.Settings.CoordReplayBinding);
        coord.Start();
        _stopActions.Push(coord.Dispose);

        // The service saves the keybinds as they are set
        var injector = new KeybindInjector(
            () => { },
            new KeybindInjector.Binding("Replay Last", "sayAgainReplayKeyButton", replay,
                () => Service.Settings.ReplayBinding,
                value => Service.UpdateBindings(value, Service.Settings.CoordReplayBinding)),
            new KeybindInjector.Binding("Replay Coord", "sayAgainReplayCoordKeyButton", coord,
                () => Service.Settings.CoordReplayBinding,
                value => Service.UpdateBindings(Service.Settings.ReplayBinding, value)));
        injector.Start();
        _stopActions.Push(injector.Dispose);
    }

    // The selected track can only be read on vatSys's UI thread, so it is kept here as it changes
    void StartSelectedPilot()
    {
        MMI.SelectedTrackChanged += OnSelectedTrackChanged;
        MMI.SelectedGroundTrackChanged += OnSelectedTrackChanged;
        _stopActions.Push(() =>
        {
            MMI.SelectedTrackChanged -= OnSelectedTrackChanged;
            MMI.SelectedGroundTrackChanged -= OnSelectedTrackChanged;
        });
        OnSelectedTrackChanged(null, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ vatSys's events (vatSys must never see an exception)

    void OnRxStarted(object? sender, uint frequencyHz) => Guard(Service.OnRxStarted);

    void OnOverYou(object? sender, OverYouEventArgs e) =>
        Guard(() => Service.OnOverYou(e.FrequencyHz, e.Callsign, Audio.Transmitting));

    void OnTransmittingChanged(object? sender, EventArgs e) => Guard(() => Service.OnTransmittingChanged(Audio.Transmitting));

    void OnAfvDisconnected(object? sender, EventArgs e) => Guard(() =>
    {
        _hook?.ResetTaps();
        Service.OnAfvDisconnected();
    });

    void OnNetworkDisconnected(object? sender, EventArgs e) => Guard(() =>
    {
        _hook?.ResetTaps();
        Service.OnNetworkDisconnected();
    });

    void OnSelectedTrackChanged(object? sender, EventArgs e) => Guard(() =>
    {
        var pilot = (MMI.SelectedTrack ?? MMI.SelectedGroundTrack)?.GetPilot();
        _selectedPilot = pilot is null || string.IsNullOrEmpty(pilot.Callsign)
            ? null
            : new SelectedPilot(pilot.Callsign, string.IsNullOrWhiteSpace(pilot.RealName) ? null : pilot.RealName);
    });

    void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Say Again: a vatSys event failed");
        }
    }

    // ------------------------------------------------------------------ ISayAgainRadio

    public bool Transmitting => Audio.Transmitting;

    public bool TransmittingOnFrequency => Audio.Transmitting && !Audio.SelcalTransmitting && AFV.IsConnected;

    public (uint FrequencyHz, string? Callsign) DescribeTransmit()
    {
        uint hz = 0;
        foreach (var frequency in Audio.VSCSFrequencies.ToList())
        {
            if (frequency.Transmit)
            {
                hz = frequency.Frequency;
                break;
            }
        }

        return (hz, Network.Callsign);
    }

    public float MicGainDb => AFV.InputVolume;

    public bool Receiving => _hook?.IsReceiving ?? false;

    public IReadOnlyList<uint> CalledOverFrequencies() => _hook?.CalledOverFrequencies() ?? [];

    public IReadOnlyList<LineInfo> ActiveLines() => VatSysBridge.GetActiveLines();

    public string FrequencyName(uint frequencyHz) => VatSysBridge.FrequencyName(frequencyHz);

    public SelectedPilot? SelectedPilot() => _selectedPilot;

    public bool CanRequestBreak() => _requestBreak && VatSysBridge.CanRequestBreak();

    public bool RequestBreakOn() => _requestBreak && VatSysBridge.RequestBreakOn();

    public void ToggleRequestBreak()
    {
        if (_requestBreak) VatSysBridge.ToggleRequestBreak();
    }

    public IReadOnlyList<string> Status()
    {
        var lines = new List<string>();
        var hook = _hook;
        if (hook is { IsHooked: true })
        {
            var taps = hook.TapCount;
            lines.Add($"Listening: {taps} receiver" + (taps == 1 ? "" : "s"));
        }
        else
        {
            lines.Add("Waiting for Audio for VATSIM");
        }

        if (_coordHook is { } coordHook)
        {
            var open = VatSysBridge.GetActiveLines().Count(l => l.IsOpen);
            lines.Add(coordHook.IsHooked ? $"Lines: {open} open" : "Lines: waiting");
        }

        if (_micHook is { } micHook)
        {
            lines.Add("Microphone: " + (micHook.AfvHooked ? "listening" : "waiting"));
        }

        return lines;
    }

    // ------------------------------------------------------------------ settings

    SayAgainSettings LoadSettings()
    {
        if (_settings.SayAgain is { } saved) return saved;

        // First start: bring across the standalone Say Again plugin's settings, if it was used on this computer
        var settings = ImportStandaloneSettings() ?? new SayAgainSettings();
        SaveSettings(settings);
        return settings;
    }

    void SaveSettings(SayAgainSettings settings)
    {
        _settings.SayAgain = settings.Clone();
        _settings.Save();
    }

    SayAgainSettings? ImportStandaloneSettings()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFVReplay", "settings.xml");
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var serializer = new XmlSerializer(typeof(SayAgainSettings), new XmlRootAttribute("ReplaySettings"));
            if (serializer.Deserialize(stream) is not SayAgainSettings imported) return null;
            imported.Normalise();
            _logger.LogInformation("Say Again: settings brought across from the Say Again plugin");
            return imported;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Say Again: the Say Again plugin's settings could not be read");
            return null;
        }
    }
}
