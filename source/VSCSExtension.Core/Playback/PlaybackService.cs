using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.Core.Playback;

/// <summary>
/// Recording and replay: keeps the last few minutes of frequency and line calls in memory, and replays them on the SAY
/// AGAIN key, PLAY BACK, and the replay keybinds.
/// </summary>
/// <remarks>
/// <para>This owns everything that does not touch vatSys: the stores of calls, the replay players, and the recorders.
/// The extension hooks vatSys's audio into it (see <see cref="Store"/>, <see cref="Finalizer"/>, <see cref="Player"/>,
/// <see cref="OwnTx"/> and <see cref="CoordRecorder"/>) and tells it what happens in vatSys (the <c>On...</c>
/// methods). The radio, the lines, and AFK come from their own services.</para>
/// <para>Privacy: calls are only ever kept in memory, for at most 5 minutes (frequency) or 10 minutes (lines). They are
/// wiped on disconnect and when this is disposed. Nothing about them is logged.</para>
/// </remarks>
public sealed class PlaybackService : IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    readonly IRadioProvider _radio;
    readonly CoordinationService _coordination;
    readonly AfkService _afk;
    readonly ISettingsProvider<PlaybackSettings> _store;
    readonly ILogger _logger;
    readonly object _settingsSync = new();
    PlaybackSettings _settings;
    Timer? _timer;
    int _callsChanged;
    bool _disposed;

    /// <param name="store">Where the settings are kept.</param>
    /// <param name="radio">The controller's radio: transmitting stops a replay, and it names the frequencies.</param>
    /// <param name="coordination">The lines, for who a line call was with.</param>
    /// <param name="afk">AFK: calls made while away are kept, and the list is marked.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public PlaybackService(
        ISettingsProvider<PlaybackSettings> store,
        IRadioProvider radio,
        CoordinationService coordination,
        AfkService afk,
        ILogger<PlaybackService> logger)
    {
        _logger = logger;
        var settings = store.Load();
        _settings = settings.Clone();
        _settings.Normalise();
        _store = store;
        _radio = radio;
        _coordination = coordination;
        _afk = afk;

        Store = new ClipStore();
        Player = new ReplayPlayer();
        CoordStore = new ClipStore(ClipStore.CoordMaxRetention);
        CoordPlayer = new ReplayPlayer();
        Playlist = new Playlist(Store, Player, CoordStore, CoordPlayer, logger);
        Finalizer = new ClipFinalizer(Store, radio.FrequencyName, logger);

        // Only one replay at a time, so it is always clear what you are hearing
        Player.PlaybackStarted += (_, _) => CoordPlayer.Stop();
        CoordPlayer.PlaybackStarted += (_, _) => Player.Stop();

        Store.Changed += OnCallsChanged;
        CoordStore.Changed += OnCallsChanged;
        _afk.Changed += OnAfkChanged;
        _radio.TransmittingChanged += OnTransmittingChanged;

        ApplySettings(_settings);
    }

    public PlaybackSettings Settings
    {
        get
        {
            lock (_settingsSync) return _settings;
        }
    }

    // Frequency calls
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

    /// <summary>Why calls are not recorded, or null if they are.</summary>
    public string? DisabledReason { get; private set; }

    /// <summary>Why line calls are not recorded, or null if they are.</summary>
    public string? CoordDisabledReason { get; private set; }

    /// <summary>A replay is playing (not paused).</summary>
    public bool Replaying => Replays(Player) || Replays(CoordPlayer);

    /// <summary>Line audio is coming or going now, as the line recorder hears it.</summary>
    public bool LineAudio => CoordRecorder?.LineOpen ?? false;

    /// <summary>Raised about five times a second, and on each key press. Can be raised on any thread.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised when the list changes. Can be raised on any thread.</summary>
    public event EventHandler? CallsChanged;

    /// <summary>Raised when the settings change. Can be raised on any thread.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Starts keeping the state up to date.</summary>
    public void Start() => _timer ??= new Timer(_ => Tick(), null, TickInterval, TickInterval);

    /// <summary>Calls cannot be recorded with this vatSys: the UI shows why.</summary>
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
        CoordFinalizer = new ClipFinalizer(CoordStore, _ => "Coord", _logger);
        CoordConversation = new CoordConversation(
            CoordFinalizer.Enqueue,
            Store.Snapshot,
            // One call per line call, pauses included: the line's state, backed up by line audio arriving
            lineOpen: () => CoordRecorder?.LineOpen ?? false,
            lines: ActiveLines);
        CoordRecorder = new CoordRecorder(
            CoordConversation.Add,
            _ =>
            {
                if (Settings.StopOnNewCall) CoordPlayer.Stop();
            });
    }

    /// <summary>Records the controller's own frequency transmissions, from the microphone.</summary>
    /// <param name="transmittingOnFrequency">A frequency transmission is going out (not a SELCAL, say).</param>
    /// <param name="describe">The frequency transmitted on (the first, if several) and the controller's callsign.</param>
    /// <param name="micGainDb">The gain, in dB, applied to the microphone before it is sent.</param>
    public void EnableOwnTransmissions(
        Func<bool> transmittingOnFrequency,
        Func<(uint FrequencyHz, string Callsign)> describe,
        Func<float> micGainDb)
    {
        OwnTx ??= new OwnTxRecorder(Finalizer.Enqueue, transmittingOnFrequency, describe, gainDb: micGainDb);
    }

    // ------------------------------------------------------------------ what the UI does

    public PlaybackSnapshot GetSnapshot() => new(GetState(), GetCalls(), GetSettings());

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
    /// Plays a call from the start, instead of any call playing. Played <paramref name="continuously"/>, it carries on
    /// into the next newer call when it ends.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call is no longer kept.</exception>
    public void Play(long callId, bool continuously)
    {
        var clip = Playlist.Items().FirstOrDefault(c => c.Id == callId)
                   ?? throw new InvalidOperationException("That call is no longer kept");
        Playlist.Play(clip, continuously);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Plays the newest frequency call from someone else, if there is one.</summary>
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

    /// <summary>Holds the call playing where it is. Does nothing if nothing is playing.</summary>
    public void Pause()
    {
        Playlist.Pause();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Carries on with the paused call. Does nothing if nothing is paused.</summary>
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

    /// <summary>PLAY BACK's DELETE ALL: stops any replay and deletes every call kept.</summary>
    public void DeleteAll()
    {
        Playlist.Stop();
        Store.Clear();
        CoordStore.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ what happens in vatSys

    /// <summary>A new call has started on a frequency (on the audio thread).</summary>
    public void OnFrequencyCallStarted()
    {
        if (Settings.StopOnNewCall) Player.Stop();
    }

    /// <summary>
    /// Audio for VATSIM disconnected: frequency calls are wiped (the extension resets its receiver taps first).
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

    static bool Replays(ReplayPlayer player) => player.PlayingClip is not null && !player.IsPaused;

    // The hotlines and coldlines with a call on them, for who a line call was with
    IReadOnlyList<LineInfo> ActiveLines() => _coordination.GetLines()
        .Where(l => l.Type is LineType.Hotline or LineType.Coldline && l.State != LineState.Idle)
        .Select(l => new LineInfo(
            l.Callsign ?? l.Label.FirstOrDefault(),
            l.Type.ToString(),
            l.State == LineState.Connected,
            callsignFromAtc: l.Callsign is not null))
        .ToList();

    // ------------------------------------------------------------------ what the UI shows

    public PlaybackState GetState()
    {
        NowPlaying? playing = null;
        var player = Player.IsPlaying ? Player : CoordPlayer.IsPlaying ? CoordPlayer : null;
        if (player?.PlayingClip is { } clip)
        {
            var (position, length) = player.Time;
            playing = new NowPlaying(clip.Id, Who(clip), Where(clip), player.IsPaused, Playlist.Continuous, position, length);
        }

        return new PlaybackState(DisabledReason is null, DisabledReason, playing);
    }

    public IReadOnlyList<PlaybackRow> GetCalls()
    {
        var rows = new List<PlaybackRow>();
        foreach (var row in AfkMarker.Place(Playlist.Items(), _afk.Periods))
        {
            switch (row)
            {
                case Clip clip:
                    rows.Add(new PlaybackRow(PlaybackRowKind.Call, ToCall(clip), null));
                    break;
                case AfkMarker marker:
                    rows.Add(new PlaybackRow(marker.Away ? PlaybackRowKind.Away : PlaybackRowKind.Back, null, marker.AtUtc));
                    break;
            }
        }

        return rows;
    }

    static RecordedCall ToCall(Clip clip) => new(
        clip.Id,
        clip.IsCoord ? CallDirection.Coord : clip.IsOwn ? CallDirection.Tx : CallDirection.Rx,
        clip.IsCoord && clip.FrequencyName is "Hotline" or "Coldline" ? clip.FrequencyName : null,
        clip.StartUtc,
        clip.EndUtc,
        clip.IsSilent ? 0 : Math.Round(clip.Duration.TotalSeconds, 1),
        clip.Callsigns.ToList(),
        clip.FrequencyHz,
        clip.Blocked,
        clip.BlockedWhileTransmitting,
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

    // ------------------------------------------------------------------ housekeeping

    // Calls made while away are kept until the usual keep time after AFK ends
    void OnAfkChanged(object? sender, EventArgs e)
    {
        var hold = _afk.On;
        Store.HoldNew = hold;
        CoordStore.HoldNew = hold;
        OnCallsChanged(sender, e);
    }

    void ApplySettings(PlaybackSettings settings)
    {
        Store.Retention = TimeSpan.FromMinutes(settings.RetentionMinutes);
        CoordStore.Retention = TimeSpan.FromMinutes(settings.CoordRetentionMinutes);
        Player.Volume = CoordPlayer.Volume = settings.VolumePercent / 100f;
        Player.Speed = CoordPlayer.Speed = settings.SpeedPercent / 100f;
    }

    void Save(PlaybackSettings settings) => _store.Save(settings);

    void OnCallsChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref _callsChanged, 1);

    void Tick()
    {
        if (_disposed) return;
        try
        {
            var now = DateTime.UtcNow;
            Store.Prune(now);
            CoordStore.Prune(now);

            if (Interlocked.Exchange(ref _callsChanged, 0) == 1) CallsChanged?.Invoke(this, EventArgs.Empty);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("playback tick failed: {Error}", ex.GetType().Name);
        }
    }

    /// <summary>Stops everything and wipes every call. The extension unhooks vatSys before this.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _afk.Changed -= OnAfkChanged;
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
