using Microsoft.Extensions.Logging;
using NAudio.Wave;
using VSCSExtension.Core.Afk.Messages;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Playback.Messages;
using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.Core.Playback;

/// <summary>
/// Recording and replay: keeps the last few minutes of transmissions and line calls in memory, and replays them on the
/// SAY AGAIN key, PLAY BACK, and the replay keybinds.
/// </summary>
/// <remarks>
/// <para>This owns the recordings (<see cref="Recordings"/>, transmissions and line calls together) and the replayer. The
/// recordings come from capture (<see cref="RecordingCaptured"/>), and go when capture wipes them
/// (<see cref="CaptureWiped"/>). The extension puts the replayer's outputs into vatSys's mixes (see
/// <see cref="Replayer"/>).</para>
/// <para>Privacy: recordings are only ever kept in memory, for at most 5 minutes (transmissions) or 10 minutes (line
/// calls). They are wiped on disconnect and when this is disposed. Nothing about them is logged.</para>
/// </remarks>
public sealed class PlaybackService : IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    readonly IMessageBus _bus;
    readonly TimeProvider _time;
    readonly ISettingsProvider<PlaybackSettings> _store;
    readonly ILogger _logger;
    readonly object _settingsSync = new();
    readonly IDisposable[] _subscriptions;
    PlaybackSettings _settings;
    ITimer? _timer;
    int _recordingsChanged;
    readonly object _replaySync = new();
    bool _replaying; // under _replaySync: ReplayStarted was published, and ReplayEnded not yet
    bool _disposed;

    /// <param name="store">Where the settings are kept.</param>
    /// <param name="bus">
    /// What happens: the recordings captured and wiped; a transmission received, speech on a line, or the controller
    /// transmitting stops a replay (<see cref="IncomingTransmissionStarted"/>, <see cref="LineSpeechStarted"/>,
    /// <see cref="OwnTransmissionStarted"/>); and what is recorded while AFK is on is kept (<see cref="AfkChanged"/>).
    /// </param>
    /// <param name="time">The time, which recordings expire by.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public PlaybackService(
        ISettingsProvider<PlaybackSettings> store,
        IMessageBus bus,
        TimeProvider time,
        ILogger<PlaybackService> logger)
    {
        _logger = logger;
        var settings = store.Load();
        _settings = settings.Clone();
        _settings.Normalise();
        _store = store;
        _bus = bus;
        _time = time;

        Recordings = new ClipStore(time);
        Replayer = new Replayer(Recordings, logger);

        Recordings.Changed += OnRecordingsChanged;
        _subscriptions =
        [
            bus.Subscribe<RecordingCaptured>(OnRecordingCaptured),
            bus.Subscribe<CaptureWiped>(OnCaptureWiped),
            bus.Subscribe<CaptureUnavailable>(m => Disable(m.Reason)),
            bus.Subscribe<IncomingTransmissionStarted>(OnIncomingTransmissionStarted),
            bus.Subscribe<LineSpeechStarted>(OnLineSpeechStarted),
            bus.Subscribe<OwnTransmissionStarted>(OnOwnTransmissionStarted),
            bus.Subscribe<AfkChanged>(OnAfkChanged),
            bus.Subscribe<ReplayKeyPressed>(OnReplayKeyPressed),
            bus.Subscribe<ReplayKeybindsChanged>(m => UpdateBindings(m.Replay, m.LineCallReplay)),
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

    // The recordings kept: transmissions up to 5 minutes, line calls up to 10
    ClipStore Recordings { get; }

    Replayer Replayer { get; }

    /// <summary>Where transmissions are replayed: the extension puts it in vatSys's frequency mix.</summary>
    public ISampleProvider TransmissionOutput => Replayer.TransmissionOutput;

    /// <summary>Where line calls are replayed: the extension puts it in vatSys's lines' mix.</summary>
    public ISampleProvider LineCallOutput => Replayer.LineCallOutput;

    /// <summary>Why nothing is recorded, or null if recording works.</summary>
    public string? DisabledReason { get; private set; }

    /// <summary>
    /// The replay or the recordings changed: publishes <see cref="ReplayStarted"/> or <see cref="ReplayEnded"/> if a replay
    /// started or stopped playing, and raises <see cref="StateChanged"/>.
    /// </summary>
    void OnStateChanged()
    {
        FollowReplay();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // A replay can end by itself, on the audio thread, so this is also checked every tick
    void FollowReplay()
    {
        lock (_replaySync)
        {
            var replaying = Replayer.Status() is { Paused: false };
            if (replaying == _replaying) return;
            _replaying = replaying;
            if (replaying) _bus.Publish(new ReplayStarted());
            else _bus.Publish(new ReplayEnded());
        }
    }

    /// <summary>Raised about five times a second, and on each key press. Can be raised on any thread.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised when the list changes. Can be raised on any thread.</summary>
    public event EventHandler? RecordingsChanged;

    /// <summary>Raised when the settings change. Can be raised on any thread.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Starts keeping the state up to date.</summary>
    public void Start() => _timer ??= _time.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);

    // Nothing can be recorded with this vatSys (or not by this extension): the UI shows why
    void Disable(string reason)
    {
        DisabledReason = reason;
        OnStateChanged();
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

    // vatSys's Keyboard window has changed a replay keybind
    void UpdateBindings(string replay, string coordReplay)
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
        var clip = Recordings.Snapshot().FirstOrDefault(c => c.Id == recordingId)
                   ?? throw new InvalidOperationException("That recording is no longer kept");
        Replayer.Play(clip, continuously);
        OnStateChanged();
    }

    /// <summary>Plays the newest transmission received, if there is one.</summary>
    public void PlayLatest()
    {
        if (DisabledReason is not null) return;
        Replayer.PlayLatest(lineCall: false);
        OnStateChanged();
    }

    /// <summary>Plays the newest line call from someone else, if there is one.</summary>
    public void PlayLatestCoord()
    {
        if (DisabledReason is not null) return;
        Replayer.PlayLatest(lineCall: true);
        OnStateChanged();
    }

    /// <summary>Holds the recording playing where it is. Does nothing if nothing is playing.</summary>
    public void Pause()
    {
        Replayer.Pause();
        OnStateChanged();
    }

    /// <summary>Carries on with the paused recording. Does nothing if nothing is paused.</summary>
    public void Resume()
    {
        Replayer.Resume();
        OnStateChanged();
    }

    /// <summary>Stops any replay, frequency or line, and continuous play.</summary>
    public void Stop()
    {
        Replayer.Stop();
        OnStateChanged();
    }

    /// <summary>PLAY BACK's DELETE ALL: stops any replay and deletes every recording kept.</summary>
    public void DeleteAll()
    {
        Replayer.Stop();
        Recordings.Clear();
        OnStateChanged();
    }

    // ------------------------------------------------------------------ what happens in vatSys

    void OnIncomingTransmissionStarted(IncomingTransmissionStarted message)
    {
        if (!Settings.StopOnNewAudio) return;
        Replayer.StopTransmission();
        FollowReplay();
    }

    // The replay keybinds act as the SAY AGAIN key does: pause or resume the replay, else play the latest
    void OnReplayKeyPressed(ReplayKeyPressed message)
    {
        var playing = GetState().Playing;
        if (playing is null)
        {
            if (message.Key == ReplayKey.LineCall) PlayLatestCoord();
            else PlayLatest();
        }
        else if (playing.Paused)
        {
            Resume();
        }
        else
        {
            Pause();
        }
    }

    void OnLineSpeechStarted(LineSpeechStarted message)
    {
        if (!Settings.StopOnNewAudio) return;
        Replayer.StopLineCall();
        FollowReplay();
    }

    // Never talk over yourself
    void OnOwnTransmissionStarted(OwnTransmissionStarted message)
    {
        Replayer.Stop();
        FollowReplay();
    }

    // A transmission or line call captured: kept, to be played
    void OnRecordingCaptured(RecordingCaptured message)
    {
        var r = message.Recording;
        var clip = new Clip(Recordings.NextId(), r.StartUtc, r.EndUtc, r.FrequencyHz, r.Line, r.Participants, r.Blocked,
            r.Frames.ToList(), r.SampleCount, r.IsOwn, r.IsSilent, r.BlockedWhileTransmitting)
        {
            SpeechLevel = r.SpeechLevel,
        };
        Recordings.Add(clip);
    }

    // Capture wiped: so are the recordings it made. On an AFV disconnect, transmissions; on a network disconnect, all.
    void OnCaptureWiped(CaptureWiped message)
    {
        if (message.Kind == WipeKind.Transmissions) WipeTransmissions();
        else WipeAll();
    }

    /// <summary>Transmissions the SAY AGAIN key and the PLAY BACK page can no longer play.</summary>
    void WipeTransmissions()
    {
        Replayer.StopTransmission();
        Recordings.ClearTransmissions();
        FollowReplay();
    }

    void WipeAll()
    {
        Replayer.Stop();
        Recordings.Clear();
        FollowReplay();
    }

    // ------------------------------------------------------------------ what the UI shows

    public PlaybackState GetState()
    {
        NowPlaying? playing = null;
        if (Replayer.Status() is { } status)
            playing = new NowPlaying(ToRecording(status.Clip), status.Paused, status.Continuous, status.Position, status.Length);

        return new PlaybackState(DisabledReason is null, DisabledReason, playing);
    }

    /// <summary>The recordings kept, transmissions and line calls, newest first.</summary>
    public IReadOnlyList<Recording> GetRecordings() => Recordings.Snapshot().Select(ToRecording).ToList();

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
        Recordings.HoldNew = message.On;
    }

    void ApplySettings(PlaybackSettings settings)
    {
        Recordings.TransmissionRetention = TimeSpan.FromMinutes(settings.RetentionMinutes);
        Recordings.LineCallRetention = TimeSpan.FromMinutes(settings.CoordRetentionMinutes);
        Replayer.Volume = settings.VolumePercent / 100f;
        Replayer.Speed = settings.SpeedPercent / 100f;
    }

    void Save(PlaybackSettings settings) => _store.Save(settings);

    void OnRecordingsChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref _recordingsChanged, 1);

    void Tick()
    {
        if (_disposed) return;
        try
        {
            Recordings.Prune();

            if (Interlocked.Exchange(ref _recordingsChanged, 0) == 1) RecordingsChanged?.Invoke(this, EventArgs.Empty);
            OnStateChanged();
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
        Try(() => _timer?.Dispose());
        Try(WipeAll);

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
