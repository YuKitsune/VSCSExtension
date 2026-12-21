using Microsoft.Extensions.Logging;
using vatsys;
using VatSysExtensions.Core;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Playback;
using VSCSExtension.Media;
using VSCSExtension.VatSys.Input;

namespace VSCSExtension.VatSys.Hooks;

/// <summary>
/// Hooks vatSys's frequency and line audio, the microphone, the replay keybinds, and handoffs into recording and
/// replay (<see cref="PlaybackService"/>), the alerts (<see cref="AlertService"/>) and the media effects
/// (<see cref="AudioEffects"/>), and tells them what vatSys is doing.
/// </summary>
/// <remarks>
/// vatSys has no API for any of this, so it reaches into vatSys's internals (<see cref="VatSysBridge"/>). Each part is
/// optional: if vatSys has changed so that one part cannot work, that part is switched off with an error, and the rest
/// carries on. <see cref="Dispose"/> undoes everything, so that a reloaded build of the extension can start again
/// cleanly. The services it hooks up are disposed by the container, after this.
/// </remarks>
sealed class VatSysHooks(
    PlaybackService playback,
    AlertService alerts,
    AudioEffects effects,
    IMessageBus bus,
    TimeProvider time,
    ILoggerFactory loggerFactory,
    IErrorWindow errorWindow) : IDisposable
{
    // The standalone Say Again plugin claims this when it loads, so that only one copy records and replays
    const string LoadedFromKey = "AFVReplay.LoadedFrom";
    // How often the hooks check that vatSys hasn't replaced what they hooked, and tick their recorders
    static readonly TimeSpan HookInterval = TimeSpan.FromMilliseconds(250);

    readonly ILogger logger = loggerFactory.CreateLogger<VatSysHooks>();
    readonly Stack<Action> _stopActions = new();
    AudioHook? _hook;
    CoordHook? _coordHook;
    MicHook? _micHook;

    /// <summary>Hooks vatSys. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        try
        {
            if (!ClaimFromStandalonePlugin()) return;

            var missing = VatSysBridge.Validate();
            if (missing is not null)
            {
                playback.Disable($"vatSys {VatSysBridge.VatSysVersion} is not supported");
                errorWindow.ShowError(logger,
                    $"Nothing is recorded: vatSys {VatSysBridge.VatSysVersion} has changed inside ({missing}). Check for an update to the VSCS Extension.");
                return;
            }

            StartFrequency();
            StartCoord();
            StartMicrophone();
            StartHookTimer();
            StartMedia();
            StartHandoffAlert();
            StartKeybinds();
        }
        catch (Exception ex)
        {
            playback.Disable("failed to start");
            errorWindow.ShowError(logger, "Recording failed to start and is off.", ex);
        }
    }

    /// <summary>Undoes everything <see cref="Start"/> did, on vatSys's UI thread (at once, if called there).</summary>
    public void Dispose() => VatSysThread.Run(Undo);

    void Undo()
    {
        while (_stopActions.Count > 0)
        {
            try
            {
                _stopActions.Pop()();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not undo a part of hooking vatSys");
            }
        }
    }

    /// <summary>
    /// The standalone Say Again plugin records and replays the same transmissions, and has the same alerts and effects, so only
    /// one of them may run. Returns false if the plugin is running; otherwise claims them, so that the plugin turns
    /// itself off if it loads later.
    /// </summary>
    bool ClaimFromStandalonePlugin()
    {
        var here = typeof(VatSysHooks).Assembly.Location;
        if (string.IsNullOrEmpty(here)) here = Extension.Name;

        var first = AppDomain.CurrentDomain.GetData(LoadedFromKey) as string;
        var pluginLoaded = AppDomain.CurrentDomain.GetAssemblies()
            .Any(a => string.Equals(a.GetName().Name, "AFVReplay", StringComparison.OrdinalIgnoreCase));
        if (pluginLoaded || (first is not null && !string.Equals(first, here, StringComparison.OrdinalIgnoreCase)))
        {
            playback.Disable("the Say Again plugin is installed");
            errorWindow.ShowError(logger,
                "The Say Again plugin is installed as well as the VSCS Extension, which now includes everything it does. So " +
                "that nothing is recorded and replayed twice, the VSCS does not record, and has no handoff alerts " +
                "or media effects. Remove the Say Again plugin from your Plugins folder to use the VSCS's.");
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
        var hook = new AudioHook(playback.Finalizer, playback.Replayer.TransmissionOutput, bus, time, loggerFactory.CreateLogger<AudioHook>());
        _hook = hook;
        playback.EnableReceivers(hook);
        _stopActions.Push(() =>
        {
            playback.DisableReceivers();
            hook.Dispose();
            _hook = null;
        });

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
            errorWindow.ShowError(logger,
                $"Line calls cannot be replayed with vatSys {VatSysBridge.VatSysVersion} ({missing}). Transmissions can still be replayed.");
            return;
        }

        playback.EnableCoord();
        var hook = new CoordHook(playback.CoordRecorder!, playback.Replayer.LineCallOutput, loggerFactory.CreateLogger<CoordHook>());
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
            errorWindow.ShowError(logger,
                $"Your own voice cannot be recorded with vatSys {VatSysBridge.VatSysVersion} ({missing}). Transmissions you receive still are.");
            return;
        }

        playback.EnableOwnTransmissions(new VatSysMicrophone());
        // Without line calls, your side of a line call has nowhere to go: a recorder that drops it
        var coord = playback.CoordRecorder ?? new CoordRecorder(DiscardingSink.Instance, bus, time);
        var hook = new MicHook(playback.OwnTx!, coord, effects, loggerFactory.CreateLogger<MicHook>());
        _micHook = hook;
        _stopActions.Push(() =>
        {
            hook.Dispose();
            _micHook = null;
        });
    }

    // One timer for the three hooks. Stopped before they unhook: Undo runs the stop actions newest first.
    void StartHookTimer()
    {
        var timer = new Timer(_ => TickHooks(), null, TimeSpan.Zero, HookInterval);
        _stopActions.Push(timer.Dispose);
    }

    void TickHooks()
    {
        TickHook("frequency", () => _hook?.Tick());
        TickHook("line", () => _coordHook?.Tick());
        TickHook("microphone", () => _micHook?.Tick());
    }

    void TickHook(string hook, Action tick)
    {
        try { tick(); }
        catch (Exception ex) { logger.LogWarning("{Hook} hook tick failed: {Error}", hook, ex.GetType().Name); }
    }

    // Pause Media and Duck Discord
    void StartMedia()
    {
        try
        {
            var media = new WindowsMedia(loggerFactory.CreateLogger<WindowsMedia>());
            effects.EnableMediaPause(media);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Pause Media unavailable: {Error}", ex.GetType().Name);
        }

        try
        {
            effects.EnableDiscordDuck(new WindowsAppVolume(loggerFactory.CreateLogger<WindowsAppVolume>()));
            logger.LogInformation("Duck Discord ready");
        }
        catch (Exception ex)
        {
            errorWindow.ShowError(logger, "Duck Discord is unavailable. Everything else still works.", ex);
        }
    }

    void StartHandoffAlert()
    {
        try
        {
            var handoff = new HandoffMonitor(alerts, time, loggerFactory.CreateLogger<HandoffMonitor>(), errorWindow);
            handoff.Start();
            _stopActions.Push(handoff.Dispose);
        }
        catch (Exception ex)
        {
            errorWindow.ShowError(logger, "Handoff alerts are unavailable. Everything else still works.", ex);
        }
    }

    // The Replay keybinds act as the SAY AGAIN key does: pause or resume the replay, else play the latest transmission
    void PlayPauseLatest(Action playLatest)
    {
        var playing = playback.GetState().Playing;
        if (playing is null) playLatest();
        else if (playing.Paused) playback.Resume();
        else playback.Pause();
    }

    // Replay Last and Replay Coord, set in vatSys's Keyboard window
    void StartKeybinds()
    {
        var inputLogger = loggerFactory.CreateLogger<InputPoller>();
        var replay = new InputPoller(() => VatSysBridge.MainForm, () => PlayPauseLatest(playback.PlayLatest), inputLogger);
        replay.SetBinding(playback.Settings.ReplayBinding);
        replay.Start();
        _stopActions.Push(replay.Dispose);

        var coord = new InputPoller(() => VatSysBridge.MainForm, () => PlayPauseLatest(playback.PlayLatestCoord), inputLogger);
        coord.SetBinding(playback.Settings.CoordReplayBinding);
        coord.Start();
        _stopActions.Push(coord.Dispose);

        // Playback saves the keybinds as they are set
        var injector = new KeybindInjector(
            () => { },
            loggerFactory.CreateLogger<KeybindInjector>(),
            errorWindow,
            new KeybindInjector.Binding("Replay Last", "sayAgainReplayKeyButton", replay,
                () => playback.Settings.ReplayBinding,
                value => playback.UpdateBindings(value, playback.Settings.CoordReplayBinding)),
            new KeybindInjector.Binding("Replay Coord", "sayAgainReplayCoordKeyButton", coord,
                () => playback.Settings.CoordReplayBinding,
                value => playback.UpdateBindings(playback.Settings.ReplayBinding, value)));
        injector.Start();
        _stopActions.Push(injector.Dispose);
    }

    // ------------------------------------------------------------------ vatSys's events (vatSys must never see an exception)

    void OnAfvDisconnected(object? sender, EventArgs e) => Guard(() =>
    {
        _hook?.ResetTaps();
        playback.OnAfvDisconnected();
        alerts.Reset();
    });

    void OnNetworkDisconnected(object? sender, EventArgs e) => Guard(() =>
    {
        _hook?.ResetTaps();
        playback.OnNetworkDisconnected();
        alerts.Reset();
    });

    void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "A vatSys event failed");
        }
    }
}
