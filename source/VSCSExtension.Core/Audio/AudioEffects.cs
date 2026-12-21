using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.Core.Audio;

/// <summary>
/// Pause Media and Duck Discord: other apps' media pauses, and Discord goes quieter, while the radio is busy.
/// </summary>
/// <remarks>
/// The radio is busy while a frequency receives or the controller transmits, a line is open, a replay plays (not
/// paused), or a tone plays. The extension gives it Windows' media controls (<see cref="EnableMediaPause"/>) and
/// Discord's volume (<see cref="EnableDiscordDuck"/>). Thread-safe.
/// </remarks>
public sealed class AudioEffects : IEffectsState, IDisposable
{
    static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    readonly IRadioProvider _radio;
    readonly CoordinationService _coordination;
    readonly PlaybackService _playback;
    readonly AlertService _alerts;
    readonly ISettingsProvider<EffectsSettings> _store;
    readonly TimeProvider _time;
    readonly ILogger _logger;
    readonly Random _quackDice = new();
    readonly object _settingsSync = new();
    EffectsSettings _settings;
    IMediaControl? _media;
    MediaPauser? _mediaPauser;
    DiscordDucker? _ducker;
    ITimer? _timer;
    bool _disposed;

    /// <param name="store">Where the settings are kept.</param>
    /// <param name="radio">Transmitting makes the radio busy.</param>
    /// <param name="coordination">An open line makes the radio busy.</param>
    /// <param name="playback">A replay makes the radio busy.</param>
    /// <param name="alerts">A tone makes the radio busy.</param>
    /// <param name="time">The time, which media resumes by.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public AudioEffects(
        ISettingsProvider<EffectsSettings> store,
        IRadioProvider radio,
        CoordinationService coordination,
        PlaybackService playback,
        AlertService alerts,
        TimeProvider time,
        ILogger<AudioEffects> logger)
    {
        _time = time;
        _logger = logger;
        _settings = store.Load().Clone();
        _settings.Normalise();
        _store = store;
        _radio = radio;
        _coordination = coordination;
        _playback = playback;
        _alerts = alerts;
    }

    public EffectsSettings Settings
    {
        get
        {
            lock (_settingsSync) return _settings;
        }
    }

    /// <summary>Raised when the settings change. Can be raised on any thread.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>
    /// Pause Media: other apps' media pauses while the radio is busy. The effects own <paramref name="media"/>, and
    /// dispose it, if it is disposable, after resuming what they paused.
    /// </summary>
    public void EnableMediaPause(IMediaControl media)
    {
        if (_mediaPauser is not null) return;
        _media = media;
        _mediaPauser = new MediaPauser(media, this, _time, _logger);
        StartTimer();
    }

    /// <summary>Duck Discord: Discord's volume goes down while the radio is busy.</summary>
    public void EnableDiscordDuck(IAppVolume discord)
    {
        if (_ducker is not null) return;
        _ducker = new DiscordDucker(discord, this, _time, _logger);
        StartTimer();
    }

    // One timer for both effects
    void StartTimer() => _timer ??= _time.CreateTimer(_ => Tick(), null, TimeSpan.Zero, Interval);

    void Tick()
    {
        Try("Pause Media", () => _mediaPauser?.Tick());
        Try("Duck Discord", () => _ducker?.Tick());
    }

    void Try(string effect, Action tick)
    {
        try { tick(); }
        catch (Exception ex) { _logger.LogWarning("{Effect} failed: {Error}", effect, ex.GetType().Name); }
    }

    public EffectsSettings GetSettings() => Settings.Clone();

    public EffectsSettings UpdateSettings(EffectsSettings settings)
    {
        EffectsSettings applied;
        bool quack;
        lock (_settingsSync)
        {
            applied = settings.Clone();
            applied.Normalise();
            // An easter egg: 1 in 1000 times, turning Duck Discord on quacks
            quack = applied.DuckDiscord && !_settings.DuckDiscord && _quackDice.Next(1000) == 0;
            _settings = applied;
        }
        _store.Save(applied);

        if (quack) _alerts.Tones.Play(AlertTone.Quack);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        return applied.Clone();
    }

    public bool RadioBusy
    {
        get
        {
            try
            {
                return _playback.Replaying
                       || _alerts.Tones.IsPlaying
                       || _playback.Receiving
                       || _radio.Transmitting
                       || _playback.LineAudio
                       || _coordination.GetLines()
                           .Any(l => l.Type is LineType.Hotline or LineType.Coldline && l.State == LineState.Connected);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("busy check failed: {Error}", ex.GetType().Name);
                return false;
            }
        }
    }

    /// <summary>
    /// Media plays again, and Discord's volume goes back (Windows would otherwise keep it low). Can be called more than
    /// once.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        try
        {
            _mediaPauser?.Dispose();
            (_media as IDisposable)?.Dispose();
        }
        catch
        {
            // Carry on undoing the rest
        }

        try
        {
            _ducker?.Dispose();
        }
        catch
        {
            // Nothing more to undo
        }
    }
}
