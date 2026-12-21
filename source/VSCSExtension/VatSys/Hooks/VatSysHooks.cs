using Microsoft.Extensions.Logging;
using vatsys;
using VatSysExtensions.Core;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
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
    VatSysRadioProvider radio,
    ILoggerFactory loggerFactory,
    IErrorWindow errorWindow) : IDisposable
{
    // The standalone Say Again plugin claims this when it loads, so that only one copy records and replays
    const string LoadedFromKey = "AFVReplay.LoadedFrom";
    static readonly TimeSpan HookInterval = TimeSpan.FromMilliseconds(500);
    static readonly TimeSpan LineInterval = TimeSpan.FromMilliseconds(250);

    readonly ILogger logger = loggerFactory.CreateLogger<VatSysHooks>();
    readonly Stack<Action> _stopActions = new();
    AudioHook? _hook;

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
                    $"Calls are not recorded: vatSys {VatSysBridge.VatSysVersion} has changed inside ({missing}). Check for an update to the VSCS Extension.");
                return;
            }

            StartFrequency();
            StartCoord();
            StartMicrophone();
            StartMedia();
            StartHandoffAlert();
            StartKeybinds();
        }
        catch (Exception ex)
        {
            playback.Disable("failed to start");
            errorWindow.ShowError(logger, "Recording calls failed to start and is off.", ex);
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
    /// The standalone Say Again plugin records and replays the same calls, and has the same alerts and effects, so only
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
                "that calls are not recorded and replayed twice, the VSCS does not record calls, and has no handoff alerts " +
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
        var hook = new AudioHook(
            VatSysBridge.GetSoundcardSampleProvider,
            playback.Store,
            playback.Finalizer,
            playback.Player,
            loggerFactory.CreateLogger<AudioHook>(),
            isTransmitting: () => Audio.Transmitting,
            ownCallsign: () => Network.Callsign);
        hook.RxStarted += OnRxStarted;
        hook.Blocked += OnBlocked;
        hook.Start(HookInterval);
        _hook = hook;
        radio.Receivers = hook;
        _stopActions.Push(() =>
        {
            radio.Receivers = null;
            hook.RxStarted -= OnRxStarted;
            hook.Blocked -= OnBlocked;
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
            playback.DisableCoord(missing);
            errorWindow.ShowError(logger,
                $"Line calls cannot be replayed with vatSys {VatSysBridge.VatSysVersion} ({missing}). Frequency replay still works.");
            return;
        }

        playback.EnableCoord();
        var hook = new CoordHook(VatSysBridge.GetMumble, playback.CoordRecorder!, playback.CoordPlayer, playback.CoordStore,
            loggerFactory.CreateLogger<CoordHook>(), playback.CoordConversation!.Tick);
        hook.Start(LineInterval);
        _stopActions.Push(hook.Dispose);
    }

    void StartMicrophone()
    {
        var missing = VatSysBridge.ValidateMic();
        if (missing is not null)
        {
            errorWindow.ShowError(logger,
                $"Your own voice cannot be recorded with vatSys {VatSysBridge.VatSysVersion} ({missing}). Calls you receive still are.");
            return;
        }

        playback.EnableOwnTransmissions(
            transmittingOnFrequency: () => Audio.Transmitting && !Audio.SelcalTransmitting && AFV.IsConnected,
            describe: DescribeTransmit,
            micGainDb: () => AFV.InputVolume);
        // Without line calls, your side of a line call has nowhere to go: a recorder that drops it
        var coord = playback.CoordRecorder ?? new CoordRecorder(r => Array.Clear(r.Pcm, 0, r.Length), null);
        var hook = new MicHook(VatSysBridge.GetAfvInputMix, VatSysBridge.GetMumble, playback.OwnTx!, coord, () => Network.Callsign,
            () => effects.Settings.MainsNoise, loggerFactory.CreateLogger<MicHook>());
        hook.Start(LineInterval);
        _stopActions.Push(hook.Dispose);
    }

    // The frequencies the controller transmits on, and their callsign and position ID
    static (IReadOnlyList<uint> FrequenciesHz, string Callsign, string? PositionId) DescribeTransmit()
    {
        var frequencies = Audio.VSCSFrequencies.ToList().Where(f => f.Transmit).Select(f => f.Frequency).ToList();
        return (frequencies, Network.Callsign, PositionIds.FindByCallsign(Network.Callsign));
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
            var handoff = new HandoffMonitor(
                alerts.Tones,
                () => alerts.Settings.HandoffAlert,
                () => alerts.Settings.HandoffRepeat(),
                loggerFactory.CreateLogger<HandoffMonitor>(),
                errorWindow);
            handoff.Start();
            _stopActions.Push(handoff.Dispose);
        }
        catch (Exception ex)
        {
            errorWindow.ShowError(logger, "Handoff alerts are unavailable. Everything else still works.", ex);
        }
    }

    // The Replay keybinds act as the SAY AGAIN key does: pause or resume the replay, else play the latest call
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

    void OnRxStarted(object? sender, uint frequencyHz) => Guard(playback.OnFrequencyCallStarted);

    void OnBlocked(object? sender, BlockedEventArgs e) =>
        Guard(() => alerts.OnBlocked(e.FrequencyHz, e.Callsign, Audio.Transmitting));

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
