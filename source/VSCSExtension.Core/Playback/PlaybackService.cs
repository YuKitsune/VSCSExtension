using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Session;

namespace VSCSExtension.Core.Playback;

/// <summary>
/// Recording and replay: keeps the last few minutes of transmissions and line calls in memory, and replays them on the
/// SAY AGAIN key, PLAY BACK, and the replay keybinds.
/// </summary>
/// <remarks>
/// <para>This owns everything that does not touch vatSys: the stores of recordings, the replay players, and the recorders.
/// The extension hooks vatSys's audio into it (see <see cref="Store"/>, <see cref="Finalizer"/>, <see cref="Player"/>,
/// <see cref="OwnTx"/> and <see cref="CoordRecorder"/>) and tells it what happens in vatSys (the <c>On...</c>
/// methods). The radio, the lines, and AFK come from their own services.</para>
/// <para>Privacy: recordings are only ever kept in memory, for at most 5 minutes (transmissions) or 10 minutes (line
/// calls). They are wiped on disconnect and when this is disposed. Nothing about them is logged.</para>
/// </remarks>
public sealed class PlaybackService : IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    readonly IRadioProvider _radio;
    readonly CoordinationService _coordination;
    readonly ISessionProvider _session;
    readonly IMessageBus _bus;
    readonly TimeProvider _time;
    readonly ISettingsProvider<PlaybackSettings> _store;
    readonly ILogger _logger;
    readonly object _settingsSync = new();
    readonly IDisposable[] _subscriptions;
    PlaybackSettings _settings;
    ITimer? _timer;
    IFrequencyReceivers? _receivers;
    int _recordingsChanged;
    bool _disposed;

    /// <param name="store">Where the settings are kept.</param>
    /// <param name="radio">The controller's radio: transmitting stops a replay, and the controller's own transmissions go out on its frequencies.</param>
    /// <param name="coordination">The lines, for who a line call was with.</param>
    /// <param name="session">The controller's callsign and position ID, for their own transmissions.</param>
    /// <param name="bus">
    /// What happens: a transmission received or speech on a line stops a replay (<see cref="IncomingTransmissionStarted"/>,
    /// <see cref="LineSpeechStarted"/>), and what is recorded while AFK is on is kept (<see cref="AfkChanged"/>).
    /// </param>
    /// <param name="time">The time, which recordings expire by.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public PlaybackService(
        ISettingsProvider<PlaybackSettings> store,
        IRadioProvider radio,
        CoordinationService coordination,
        ISessionProvider session,
        IMessageBus bus,
        TimeProvider time,
        ILogger<PlaybackService> logger)
    {
        _logger = logger;
        var settings = store.Load();
        _settings = settings.Clone();
        _settings.Normalise();
        _store = store;
        _radio = radio;
        _coordination = coordination;
        _session = session;
        _bus = bus;
        _time = time;

        Store = new ClipStore(ClipStore.MaxRetention, time);
        Player = new ReplayPlayer();
        CoordStore = new ClipStore(ClipStore.CoordMaxRetention, time);
        CoordPlayer = new ReplayPlayer();
        Playlist = new Playlist(Store, Player, CoordStore, CoordPlayer, logger);
        Finalizer = new ClipFinalizer(Store, logger);

        // Only one replay at a time, so it is always clear what you are hearing
        Player.PlaybackStarted += (_, _) => CoordPlayer.Stop();
        CoordPlayer.PlaybackStarted += (_, _) => Player.Stop();

        Store.Changed += OnRecordingsChanged;
        CoordStore.Changed += OnRecordingsChanged;
        _radio.TransmittingChanged += OnTransmittingChanged;
        _subscriptions =
        [
            bus.Subscribe<IncomingTransmissionStarted>(OnIncomingTransmissionStarted),
            bus.Subscribe<LineSpeechStarted>(OnLineSpeechStarted),
            bus.Subscribe<AfkChanged>(OnAfkChanged),
        ];

        ApplySettings(_settings);
    }

    public PlaybackSettings Settings
    {
        get
        {
            lock (_settingsSync) return _settings;
        }
    }

    // Transmissions
    public ClipStore Store { get; }
    public ReplayPlayer Player { get; }
    public ClipFinalizer Finalizer { get; }

    // Line calls: their own store (kept up to 10 minutes), player and keybind
    public ClipStore CoordStore { get; }
    public ReplayPlayer CoordPlayer { get; }
    public ClipFinalizer? CoordFinalizer { get; private set; }
    public CoordConversation? CoordConversation { get; private set; }

    /// <summary>Cuts line audio into utterances. Null when line calls cannot be recorded with this vatSys.</summary>
    public CoordRecorder? CoordRecorder { get; private set; }

    /// <summary>Records the controller's own frequency transmissions. Null until <see cref="EnableOwnTransmissions"/>.</summary>
    public OwnTxRecorder? OwnTx { get; private set; }

    /// <summary>PLAY BACK's keys.</summary>
    public Playlist Playlist { get; }

    /// <summary>Why nothing is recorded, or null if recording works.</summary>
    public string? DisabledReason { get; private set; }

    /// <summary>Why line calls are not recorded, or null if they are.</summary>
    public string? CoordDisabledReason { get; private set; }

    /// <summary>A replay is playing (not paused).</summary>
    public bool Replaying => Replays(Player) || Replays(CoordPlayer);

    /// <summary>A transmission is being received now, as the receivers hear it. False until <see cref="EnableReceivers"/>.</summary>
    public bool Receiving => _receivers?.Receiving ?? false;

    /// <summary>Line audio is coming or going now, as the line recorder hears it.</summary>
    public bool LineAudio => CoordRecorder?.LineOpen ?? false;

    /// <summary>Raised about five times a second, and on each key press. Can be raised on any thread.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised when the list changes. Can be raised on any thread.</summary>
    public event EventHandler? RecordingsChanged;

    /// <summary>Raised when the settings change. Can be raised on any thread.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Starts keeping the state up to date.</summary>
    public void Start() => _timer ??= _time.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);

    /// <summary>Nothing can be recorded with this vatSys: the UI shows why.</summary>
    public void Disable(string reason)
    {
        DisabledReason = reason;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Line calls cannot be recorded with this vatSys.</summary>
    public void DisableCoord(string reason) => CoordDisabledReason = reason;

    /// <summary>
    /// Records line calls: utterances from both sides become one recording per line call, checked for frequency audio
    /// that bled into the line, and mixed.
    /// </summary>
    public void EnableCoord()
    {
        if (CoordRecorder is not null) return;
        CoordFinalizer = new ClipFinalizer(CoordStore, _logger);
        CoordConversation = new CoordConversation(CoordFinalizer, Store, _time);
        CoordRecorder = new CoordRecorder(CoordConversation, _bus, _time);
    }

    /// <summary>Follows the receivers that transmissions are recorded from, for <see cref="Receiving"/>.</summary>
    public void EnableReceivers(IFrequencyReceivers receivers) => _receivers = receivers;

    /// <summary>The receivers are no longer hooked: nothing is being received.</summary>
    public void DisableReceivers() => _receivers = null;

    /// <summary>Records the controller's own frequency transmissions, from <paramref name="microphone"/>.</summary>
    public void EnableOwnTransmissions(IMicrophone microphone)
    {
        OwnTx ??= new OwnTxRecorder(Finalizer, microphone, _radio, _session, _time);
    }

    // ------------------------------------------------------------------ what the UI does

    public PlaybackSnapshot GetSnapshot() => new(GetState(), GetRecordings(), GetSettings());

    public PlaybackSettings GetSettings() => Settings.Clone();

    public PlaybackSettings UpdateSettings(PlaybackSettings settings)
    {
        PlaybackSettings applied;
        lock (_settingsSync)
        {
            applied = settings.Clone();
            // The keybinds belong to vatSys's Keyboard window
            applied.ReplayBinding = _settings.ReplayBinding;
            applied.CoordReplayBinding = _settings.CoordReplayBinding;
            applied.Normalise();
            _settings = applied;
            ApplySettings(applied);
        }

        Save(applied);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        return applied.Clone();
    }

    /// <summary>vatSys's Keyboard window has changed a replay keybind.</summary>
    public void UpdateBindings(string replay, string coordReplay)
    {
        PlaybackSettings applied;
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

    /// <summary>
    /// Plays a recording from the start, instead of any recording playing. Played <paramref name="continuously"/>, it
    /// carries on into the next newer recording when it ends.
    /// </summary>
    /// <exception cref="InvalidOperationException">The recording is no longer kept.</exception>
    public void Play(long recordingId, bool continuously)
    {
        var clip = Playlist.Items().FirstOrDefault(c => c.Id == recordingId)
                   ?? throw new InvalidOperationException("That recording is no longer kept");
        Playlist.Play(clip, continuously);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Plays the newest transmission received, if there is one.</summary>
    public void PlayLatest()
    {
        if (DisabledReason is not null) return;
        Playlist.PlayLatest(coord: false);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Plays the newest line call from someone else, if there is one.</summary>
    public void PlayLatestCoord()
    {
        if (DisabledReason is not null) return;
        Playlist.PlayLatest(coord: true);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Holds the recording playing where it is. Does nothing if nothing is playing.</summary>
    public void Pause()
    {
        Playlist.Pause();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Carries on with the paused recording. Does nothing if nothing is paused.</summary>
    public void Resume()
    {
        Playlist.Resume();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops any replay, frequency or line, and continuous play.</summary>
    public void Stop()
    {
        Playlist.Stop();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>PLAY BACK's DELETE ALL: stops any replay and deletes every recording kept.</summary>
    public void DeleteAll()
    {
        Playlist.Stop();
        Store.Clear();
        CoordStore.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ what happens in vatSys

    // On the audio thread
    void OnIncomingTransmissionStarted(IncomingTransmissionStarted message)
    {
        if (Settings.StopOnNewAudio) Player.Stop();
    }

    // On vatSys's Mumble thread
    void OnLineSpeechStarted(LineSpeechStarted message)
    {
        if (Settings.StopOnNewAudio) CoordPlayer.Stop();
    }

    /// <summary>
    /// Audio for VATSIM disconnected: transmissions are wiped (the extension resets its receiver taps first).
    /// </summary>
    public void OnAfvDisconnected() => WipeFrequency();

    /// <summary>The controller disconnected from the network: everything is wiped.</summary>
    public void OnNetworkDisconnected()
    {
        WipeFrequency();
        WipeCoord();
    }

    // Never talk over yourself
    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        if (_radio.Transmitting) Playlist.Stop();
    }

    /// <summary>Transmissions the SAY AGAIN key and the PLAY BACK page can no longer play.</summary>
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

    static bool Replays(ReplayPlayer player) => player.PlayingClip is not null && !player.IsPaused;

    // The hotlines and coldlines with a call on them, for who a line call was with
    IReadOnlyList<CoordLineInfo> ActiveLines() => _coordination.GetLines()
        .Where(l => l.Type is LineType.Hotline or LineType.Coldline && l.State != LineState.Idle)
        .Select(l => new CoordLineInfo(LineName(l), l.Type.ToString(), l.State == LineState.Connected))
        .ToList();

    // Who is at the other end of a line, as its key names them: the position ID, else the callsign, else the kind of line
    static string LineName(CoordinationLine line) =>
        line.Label.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? line.Callsign ?? line.Type.ToString();

    // ------------------------------------------------------------------ what the UI shows

    public PlaybackState GetState()
    {
        NowPlaying? playing = null;
        var player = Player.IsPlaying ? Player : CoordPlayer.IsPlaying ? CoordPlayer : null;
        if (player?.PlayingClip is { } clip)
        {
            var (position, length) = player.Time;
            playing = new NowPlaying(ToRecording(clip), player.IsPaused, Playlist.Continuous, position, length);
        }

        return new PlaybackState(DisabledReason is null, DisabledReason, playing);
    }

    /// <summary>The recordings kept, transmissions and line calls, newest first.</summary>
    public IReadOnlyList<Recording> GetRecordings() => Playlist.Items().Select(ToRecording).ToList();

    static Recording ToRecording(Clip clip) => new(
        clip.Id,
        clip.IsCoord ? RecordingDirection.Coord : clip.IsOwn ? RecordingDirection.Tx : RecordingDirection.Rx,
        clip.Line,
        clip.StartUtc,
        clip.EndUtc,
        clip.IsSilent ? 0 : Math.Round(clip.Duration.TotalSeconds, 1),
        clip.Participants,
        clip.Blocked,
        clip.BlockedWhileTransmitting,
        clip.IsSilent);

    // ------------------------------------------------------------------ housekeeping

    // What is recorded while away is kept until the usual keep time after AFK ends
    void OnAfkChanged(AfkChanged message)
    {
        Store.HoldNew = message.On;
        CoordStore.HoldNew = message.On;
    }

    void ApplySettings(PlaybackSettings settings)
    {
        Store.Retention = TimeSpan.FromMinutes(settings.RetentionMinutes);
        CoordStore.Retention = TimeSpan.FromMinutes(settings.CoordRetentionMinutes);
        Player.Volume = CoordPlayer.Volume = settings.VolumePercent / 100f;
        Player.Speed = CoordPlayer.Speed = settings.SpeedPercent / 100f;
    }

    void Save(PlaybackSettings settings) => _store.Save(settings);

    void OnRecordingsChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref _recordingsChanged, 1);

    void Tick()
    {
        if (_disposed) return;
        try
        {
            Store.Prune();
            CoordStore.Prune();
            // A line call lasts as long as its line is open, pauses included: the lines' state, backed up by line audio
            // arriving
            CoordConversation?.Tick(ActiveLines(), CoordRecorder?.LineOpen ?? false);

            if (Interlocked.Exchange(ref _recordingsChanged, 0) == 1) RecordingsChanged?.Invoke(this, EventArgs.Empty);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("playback tick failed: {Error}", ex.GetType().Name);
        }
    }

    /// <summary>Stops everything and wipes every recording. The extension unhooks vatSys before this.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _radio.TransmittingChanged -= OnTransmittingChanged;
        Try(() => _timer?.Dispose());
        Try(() => CoordFinalizer?.Dispose());
        Try(() => Finalizer.Dispose());
        Try(Playlist.Stop);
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
