using VSCSExtension.Core.SayAgain.Alerts;
using VSCSExtension.Core.SayAgain.Audio;
using VSCSExtension.Core.SayAgain.Media;

namespace VSCSExtension.Core.SayAgain;

/// <summary>
/// Say Again: keeps the last few minutes of frequency and line calls in memory, and replays them.
/// </summary>
/// <remarks>
/// <para>This owns everything that does not touch vatSys: the stores of calls, the replay players, the recorders, the
/// alerts, AFK, and pausing media. The extension hooks vatSys's audio into it (see <see cref="Store"/>,
/// <see cref="Finalizer"/>, <see cref="Player"/>, <see cref="OwnTx"/> and <see cref="CoordRecorder"/>), tells it
/// what happens in vatSys (the <c>On...</c> methods), and gives it what it needs to know through
/// <see cref="ISayAgainRadio"/>.</para>
/// <para>Privacy: calls are only ever kept in memory, for at most 5 minutes (frequency) or 10 minutes (lines). They are
/// wiped on disconnect and when this is disposed. Nothing about them is logged.</para>
/// </remarks>
public sealed class SayAgainService : ISayAgain, IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);
    static readonly TimeSpan MediaInterval = TimeSpan.FromMilliseconds(100);

    readonly ISayAgainRadio _radio;
    readonly Func<Action, Task> _runOnUi;
    readonly Action<SayAgainSettings> _save;
    readonly Random _quackDice = new();
    readonly object _settingsSync = new();
    SayAgainSettings _settings;
    Timer? _timer;
    MediaPauser? _mediaPauser;
    DiscordDucker? _ducker;
    bool _afkFailed;
    int _callsChanged;
    bool _disposed;

    /// <param name="settings">The saved settings.</param>
    /// <param name="radio">What the controller's radio and lines are doing.</param>
    /// <param name="alerts">Where the handoff and Blocked tones play.</param>
    /// <param name="runOnUi">Runs an action on vatSys's UI thread. AFK uses it, since it works vatSys's Request Break.</param>
    /// <param name="save">Saves the settings after a change.</param>
    public SayAgainService(
        SayAgainSettings settings,
        ISayAgainRadio radio,
        IAlertOutput alerts,
        Func<Action, Task> runOnUi,
        Action<SayAgainSettings> save)
    {
        _settings = settings.Clone();
        _settings.Normalise();
        _radio = radio;
        _runOnUi = runOnUi;
        _save = save;

        Store = new ClipStore();
        Player = new ReplayPlayer();
        Controller = new ReplayController(Store, Player);
        CoordStore = new ClipStore(ClipStore.CoordMaxRetention);
        CoordPlayer = new ReplayPlayer();
        CoordController = new ReplayController(CoordStore, CoordPlayer);
        Playlist = new SayAgainPlaylist(Store, Controller, CoordStore, CoordController);
        Alerts = new AlertPlayer(alerts);
        OverYou = new OverYouAlert();
        Finalizer = new ClipFinalizer(Store, radio.FrequencyName);
        Afk = new AfkMode(HoldCalls, radio.CanRequestBreak, radio.RequestBreakOn, radio.ToggleRequestBreak);

        // Only one replay at a time, so it is always clear what you are hearing
        Player.PlaybackStarted += (_, _) => CoordPlayer.Stop();
        CoordPlayer.PlaybackStarted += (_, _) => Player.Stop();

        Store.Changed += OnCallsChanged;
        CoordStore.Changed += OnCallsChanged;
        Afk.Changed += OnCallsChanged;

        ApplySettings(_settings);
    }

    public SayAgainSettings Settings
    {
        get
        {
            lock (_settingsSync) return _settings;
        }
    }

    // Frequency calls
    public ClipStore Store { get; }
    public ReplayPlayer Player { get; }
    public ReplayController Controller { get; }
    public ClipFinalizer Finalizer { get; }

    // Line calls: their own store (kept up to 10 minutes), player and keybind
    public ClipStore CoordStore { get; }
    public ReplayPlayer CoordPlayer { get; }
    public ReplayController CoordController { get; }
    public ClipFinalizer? CoordFinalizer { get; private set; }
    public CoordConversation? CoordConversation { get; private set; }

    /// <summary>Cuts line audio into utterances. Null when line calls cannot be recorded with this vatSys.</summary>
    public CoordRecorder? CoordRecorder { get; private set; }

    /// <summary>Records the controller's own frequency transmissions. Null until <see cref="EnableOwnTransmissions"/>.</summary>
    public OwnTxRecorder? OwnTx { get; private set; }

    /// <summary>PLAY BACK's keys.</summary>
    public SayAgainPlaylist Playlist { get; }

    /// <summary>The handoff and Blocked tones.</summary>
    public AlertPlayer Alerts { get; }

    public OverYouAlert OverYou { get; }

    public AfkMode Afk { get; }

    /// <summary>Why Say Again does not work, or null if it does.</summary>
    public string? DisabledReason { get; private set; }

    /// <summary>Why line calls are not recorded, or null if they are.</summary>
    public string? CoordDisabledReason { get; private set; }

    public event EventHandler? StateChanged;
    public event EventHandler? CallsChanged;
    public event EventHandler? SettingsChanged;

    /// <summary>Starts keeping the state up to date. Call once the extension has hooked what it can.</summary>
    public void Start() => _timer ??= new Timer(_ => Tick(), null, TickInterval, TickInterval);

    /// <summary>Say Again cannot work with this vatSys: the UI shows why.</summary>
    public void Disable(string reason)
    {
        DisabledReason = reason;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Line calls cannot be recorded with this vatSys.</summary>
    public void DisableCoord(string reason) => CoordDisabledReason = reason;

    /// <summary>
    /// Records line calls: utterances from both sides become one call per line call, checked for frequency audio that
    /// bled into the line, and mixed.
    /// </summary>
    public void EnableCoord()
    {
        if (CoordRecorder is not null) return;
        CoordFinalizer = new ClipFinalizer(CoordStore, _ => "Coord");
        CoordConversation = new CoordConversation(
            CoordFinalizer.Enqueue,
            Store.Snapshot,
            // One call per line call, pauses included: vatSys's line state, backed up by line audio arriving
            lineOpen: () => CoordRecorder?.LineOpen ?? false,
            lines: _radio.ActiveLines);
        CoordRecorder = new CoordRecorder(
            CoordConversation.Add,
            _ =>
            {
                if (Settings.StopOnNewCall) CoordPlayer.Stop();
            });
    }

    /// <summary>Records the controller's own frequency transmissions, from the microphone.</summary>
    public void EnableOwnTransmissions()
    {
        OwnTx ??= new OwnTxRecorder(
            Finalizer.Enqueue,
            () => _radio.TransmittingOnFrequency,
            () =>
            {
                var (hz, callsign) = _radio.DescribeTransmit();
                return (hz, callsign!);
            },
            gainDb: () => _radio.MicGainDb);
    }

    /// <summary>Pause Media: other apps' media pauses while the radio is busy.</summary>
    public void EnableMediaPause(IMediaControl media)
    {
        if (_mediaPauser is not null) return;
        _mediaPauser = new MediaPauser(media, () => Settings.PauseMedia, RadioBusy, () => Settings.MediaResumeDelay());
        _mediaPauser.Start(MediaInterval);
    }

    /// <summary>Duck Discord: Discord's volume goes down while the radio is busy.</summary>
    public void EnableDiscordDuck(IAppVolume discord)
    {
        if (_ducker is not null) return;
        _ducker = new DiscordDucker(discord, () => Settings.DuckDiscord, RadioBusy, () => Settings.DuckPercent, () => Settings.MediaResumeDelay());
        _ducker.Start(MediaInterval);
    }

    // ------------------------------------------------------------------ what the UI does

    public SayAgainSnapshot GetSnapshot() => new(GetState(), GetCalls(), GetSettings());

    public SayAgainSettings GetSettings() => Settings.Clone();

    public SayAgainSettings UpdateSettings(SayAgainSettings settings)
    {
        SayAgainSettings applied;
        bool quack;
        lock (_settingsSync)
        {
            applied = settings.Clone();
            // The keybinds belong to vatSys's Keyboard window
            applied.ReplayBinding = _settings.ReplayBinding;
            applied.CoordReplayBinding = _settings.CoordReplayBinding;
            applied.Normalise();
            // An easter egg: 1 in 1000 times, turning Duck Discord on quacks
            quack = applied.DuckDiscord && !_settings.DuckDiscord && _quackDice.Next(1000) == 0;
            _settings = applied;
            ApplySettings(applied);
        }

        Save(applied);
        if (quack) Alerts.Play(AlertTone.Quack);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return applied.Clone();
    }

    /// <summary>vatSys's Keyboard window has changed a replay keybind.</summary>
    public void UpdateBindings(string replay, string coordReplay)
    {
        SayAgainSettings applied;
        lock (_settingsSync)
        {
            applied = _settings.Clone();
            applied.ReplayBinding = replay ?? "";
            applied.CoordReplayBinding = coordReplay ?? "";
            _settings = applied;
        }

        Save(applied);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PressSayAgain()
    {
        if (DisabledReason is not null) return;
        Controller.Press();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The Replay Coord keybind: as the SAY AGAIN key, for line calls.</summary>
    public void PressReplayCoord()
    {
        if (DisabledReason is not null) return;
        CoordController.Press();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PlayPause(long? callId) => Playlist.PlayPause(Find(callId));

    public void PlayContinuous(long? callId) => Playlist.PlayContinuous(Find(callId));

    public void Previous(long? callId) => Playlist.Previous(Find(callId));

    public void Next(long? callId) => Playlist.Next(Find(callId));

    public void Stop()
    {
        Playlist.Stop();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Skip(double seconds)
    {
        var player = Player.IsPlaying ? Player : CoordPlayer.IsPlaying ? CoordPlayer : null;
        if (player is null) return;
        player.Seek(player.Time.Position + seconds);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task SetAfk(bool on) => _runOnUi(() => Afk.Set(on));

    public void DismissBlocked()
    {
        OverYou.Dismiss();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DeleteAll()
    {
        Playlist.Stop();
        Store.Clear();
        CoordStore.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    Clip? Find(long? callId)
    {
        if (callId is not { } id) return null;
        return Playlist.Items().FirstOrDefault(c => c.Id == id)
               ?? throw new InvalidOperationException("That call is no longer kept");
    }

    // ------------------------------------------------------------------ what happens in vatSys

    /// <summary>A new call has started on a frequency (on the audio thread).</summary>
    public void OnRxStarted()
    {
        if (Settings.StopOnNewCall) Player.Stop();
    }

    /// <summary>
    /// A station called over the controller's transmission (on the audio thread, once a transmission). With Blocked
    /// Tone on, the tone plays now if its timing is During, otherwise when the controller lets go of push to talk.
    /// </summary>
    public void OnOverYou(uint frequencyHz, string? callsign, bool stillTransmitting)
    {
        SayAgainLog.Info("call over your transmission caught");
        var releasedAlready = OverYou.Report(callsign ?? "?", ClipFinalizer.FormatFrequency(frequencyHz), stillTransmitting, DateTime.UtcNow);
        var settings = Settings;
        if (ToneOverYou(settings) && (releasedAlready || settings.OverYouToneDuring)) Alerts.Play(AlertTone.OverYou);
    }

    /// <summary>Push to talk went down or up.</summary>
    public void OnTransmittingChanged(bool transmitting)
    {
        if (transmitting)
        {
            // Never talk over yourself
            StopAll();
            return;
        }

        var blocked = OverYou.TransmitEnded(DateTime.UtcNow);
        var settings = Settings;
        if (blocked && ToneOverYou(settings) && !settings.OverYouToneDuring) Alerts.Play(AlertTone.OverYou);
    }

    /// <summary>
    /// Audio for VATSIM disconnected: frequency calls are wiped (the extension resets its receiver taps first).
    /// </summary>
    public void OnAfvDisconnected()
    {
        WipeFrequency();
        OverYou.Reset();
    }

    /// <summary>The controller disconnected from the network: everything is wiped.</summary>
    public void OnNetworkDisconnected()
    {
        WipeFrequency();
        WipeCoord();
        OverYou.Reset();
    }

    /// <summary>Calls the SAY AGAIN key and the PLAY BACK page can no longer play.</summary>
    void WipeFrequency()
    {
        Finalizer.DiscardPending();
        OwnTx?.Reset();
        Player.Stop();
        Store.Clear();
    }

    void WipeCoord()
    {
        CoordPlayer.Stop();
        CoordRecorder?.Reset();
        CoordConversation?.Reset();
        CoordFinalizer?.DiscardPending();
        CoordStore.Clear();
    }

    /// <summary>Stops any replay, frequency or line.</summary>
    public void StopAll()
    {
        Playlist.Stop();
    }

    /// <summary>
    /// Receiving, transmitting, a line open, a replay playing (not paused), or a tone playing: other apps' media waits.
    /// </summary>
    public bool RadioBusy()
    {
        try
        {
            return Replaying(Player)
                   || Replaying(CoordPlayer)
                   || Alerts.IsPlaying
                   || _radio.Receiving
                   || _radio.Transmitting
                   || (CoordRecorder?.LineOpen ?? false)
                   || _radio.ActiveLines().Any(l => l.IsOpen);
        }
        catch (Exception ex)
        {
            SayAgainLog.Warn("busy check failed: " + ex.GetType().Name);
            return false;
        }
    }

    static bool Replaying(ReplayPlayer player) => player.PlayingClip is not null && !player.IsPaused;

    static bool ShowOverYou(SayAgainSettings settings) => settings.OverYouUi;

    static bool ToneOverYou(SayAgainSettings settings) => settings.OverYouTone;

    // ------------------------------------------------------------------ what the UI shows

    public SayAgainState GetState()
    {
        var settings = Settings;
        var now = DateTime.UtcNow;

        SayAgainPlayback? playback = null;
        var player = Player.IsPlaying ? Player : CoordPlayer.IsPlaying ? CoordPlayer : null;
        if (player?.PlayingClip is { } playing)
        {
            var (position, length) = player.Time;
            playback = new SayAgainPlayback(playing.Id, Who(playing), Where(playing), player.IsPaused, Playlist.Continuous, position, length);
        }

        SayAgainBlocked? blocked = null;
        IReadOnlyList<uint> blockedFrequencies = [];
        if (ShowOverYou(settings))
        {
            if (OverYou.Current(now) is { } overYou) blocked = new SayAgainBlocked(overYou.Callsign, overYou.Where);
            try
            {
                blockedFrequencies = _radio.CalledOverFrequencies();
            }
            catch (Exception ex)
            {
                SayAgainLog.Warn("blocked frequencies failed: " + ex.GetType().Name);
            }
        }

        var last = Store.Snapshot().FirstOrDefault(c => !c.IsOwn);
        SelectedPilot? selected = null;
        try
        {
            selected = _radio.SelectedPilot();
        }
        catch (Exception ex)
        {
            SayAgainLog.Warn("selected pilot failed: " + ex.GetType().Name);
        }

        return new SayAgainState(
            DisabledReason is null,
            DisabledReason,
            playback,
            blocked,
            blockedFrequencies,
            last is null ? null : new SayAgainLastCall(Who(last), Where(last), last.EndUtc),
            selected,
            settings.HighlightSelectedPilot,
            Afk.On,
            Status());
    }

    public IReadOnlyList<SayAgainRow> GetCalls()
    {
        var rows = new List<SayAgainRow>();
        foreach (var row in AfkMarker.Place(Playlist.Items(), Afk.Periods))
        {
            switch (row)
            {
                case Clip clip:
                    rows.Add(new SayAgainRow(SayAgainRowKind.Call, ToCall(clip), null));
                    break;
                case AfkMarker marker:
                    rows.Add(new SayAgainRow(marker.Away ? SayAgainRowKind.Away : SayAgainRowKind.Back, null, marker.AtUtc));
                    break;
            }
        }

        return rows;
    }

    static SayAgainCall ToCall(Clip clip) => new(
        clip.Id,
        clip.IsCoord ? CallDirection.Coord : clip.IsOwn ? CallDirection.Tx : CallDirection.Rx,
        clip.IsCoord && clip.FrequencyName is "Hotline" or "Coldline" ? clip.FrequencyName : null,
        clip.StartUtc,
        clip.EndUtc,
        clip.IsSilent ? 0 : Math.Round(clip.Duration.TotalSeconds, 1),
        clip.Callsigns.ToList(),
        clip.FrequencyHz,
        clip.Blocked,
        clip.OverYou,
        clip.IsSilent);

    /// <summary>Who called, as the SAY AGAIN key shows it: "QFA123", "You", or the controllers on a line call.</summary>
    static string Who(Clip clip) =>
        clip.IsCoord ? clip.CallsignText : clip.IsOwn ? "You" : clip.Callsigns.FirstOrDefault() ?? "?";

    /// <summary>"118.500" for a frequency call (the last word of "Gingin T 118.500"); "Hotline", "Coldline" or "Coord" for a line call.</summary>
    static string Where(Clip clip)
    {
        if (clip.IsCoord) return string.IsNullOrEmpty(clip.FrequencyName) ? "Coord" : clip.FrequencyName;
        var parts = (clip.FrequencyName ?? "").Split(' ');
        return parts[parts.Length - 1];
    }

    /// <summary>What Say Again is hooked into, for the settings page. Counts only: no callsigns or frequencies.</summary>
    IReadOnlyList<string> Status()
    {
        if (DisabledReason is not null) return ["Disabled: " + DisabledReason];

        var lines = new List<string>();
        try
        {
            lines.AddRange(_radio.Status());
        }
        catch (Exception ex)
        {
            SayAgainLog.Warn("status failed: " + ex.GetType().Name);
        }

        var overYou = OverYou.Count;
        lines.Add($"TX/RX: {Finalizer.Transmitted}/{Finalizer.Received}" + (overYou > 0 ? $", {overYou} over you" : ""));
        if (CoordDisabledReason is not null)
        {
            lines.Add("Coord: unavailable");
        }
        else if (CoordConversation is { } conversation)
        {
            var (remote, own, dropped) = conversation.Counts;
            var silent = conversation.SilentCalls;
            lines.Add($"Coord: {remote} heard, {own} you" + (dropped > 0 ? $", {dropped} dup" : "") + (silent > 0 ? $", {silent} silent" : ""));
        }

        lines.Add("Discord: " + DiscordStatus());
        return lines;
    }

    string DiscordStatus() => _ducker?.State switch
    {
        null => "unavailable",
        DiscordState.Off => "Duck Discord is off",
        DiscordState.NotRunning => "not running",
        DiscordState.NoAudio => "running, no audio yet",
        DiscordState.Ready => "found, ready to duck",
        DiscordState.Lowered => "ducked now",
        _ => "checking...",
    };

    // ------------------------------------------------------------------ housekeeping

    void HoldCalls(bool hold)
    {
        Store.HoldNew = hold;
        CoordStore.HoldNew = hold;
    }

    void ApplySettings(SayAgainSettings settings)
    {
        Store.Retention = TimeSpan.FromMinutes(settings.RetentionMinutes);
        CoordStore.Retention = TimeSpan.FromMinutes(settings.CoordRetentionMinutes);
        Player.Volume = CoordPlayer.Volume = settings.VolumePercent / 100f;
        Player.Speed = CoordPlayer.Speed = settings.SpeedPercent / 100f;
    }

    void Save(SayAgainSettings settings)
    {
        try
        {
            _save(settings);
        }
        catch (Exception ex)
        {
            SayAgainLog.UserError("Say Again could not save its settings.", ex);
        }
    }

    void OnCallsChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref _callsChanged, 1);

    void Tick()
    {
        if (_disposed) return;
        try
        {
            var now = DateTime.UtcNow;
            Store.Prune(now);
            CoordStore.Prune(now);

            // AFK follows vatSys's Request Break, which can only be read on the UI thread
            if (Afk.On) _ = _runOnUi(TickAfk);

            if (Interlocked.Exchange(ref _callsChanged, 0) == 1) CallsChanged?.Invoke(this, EventArgs.Empty);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            SayAgainLog.Warn("tick failed: " + ex.GetType().Name);
        }
    }

    void TickAfk()
    {
        if (_afkFailed) return;
        try
        {
            Afk.Tick();
        }
        catch (Exception ex)
        {
            _afkFailed = true;
            SayAgainLog.UserError("Say Again: AFK stopped following Request Break.", ex);
        }
    }

    /// <summary>Stops everything and wipes every call. The extension unhooks vatSys before this.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Try(() => _timer?.Dispose());
        // Media plays again, and Discord's volume goes back (Windows would otherwise keep it low)
        Try(() => _mediaPauser?.Dispose());
        Try(() => _ducker?.Dispose());
        Try(() => CoordFinalizer?.Dispose());
        Try(() => Finalizer.Dispose());
        Try(StopAll);
        Try(WipeCoord);
        Try(WipeFrequency);

        static void Try(Action action)
        {
            try
            {
                action();
            }
            catch
            {
                // Carry on undoing the rest
            }
        }
    }
}
