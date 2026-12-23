using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Audio.Messages;
using VSCSExtension.Core.Activity.Messages;
using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Audio;

/// <summary>
/// Pause Media and Duck Discord: other apps' media pauses, and Discord goes quieter, while the radio is busy.
/// </summary>
/// <remarks>
/// The radio is busy while there is any <see cref="AudioActivity"/>: a frequency receiving, the controller transmitting, a
/// line open, a replay playing (not paused), or a tone playing. The extension gives it Windows' media controls
/// (<see cref="EnableMediaPause"/>) and Discord's volume (<see cref="EnableDiscordDuck"/>). Publishes
/// <see cref="EffectsSettingsChanged"/>. Thread-safe.
/// </remarks>
public sealed class AudioEffects : IEffectsState, IDisposable
{
    static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    readonly IMessageBus _bus;
    readonly ISettingsProvider<EffectsSettings> _store;
    readonly TimeProvider _time;
    readonly ILogger _logger;
    readonly Random _quackDice = new();
    readonly object _sync = new();
    readonly IDisposable _subscription;
    EffectsSettings _settings;
    bool _busy;
    IMediaControl? _media;
    MediaPauser? _mediaPauser;
    DiscordDucker? _ducker;
    ITimer? _timer;
    bool _disposed;

    /// <param name="store">Where the settings are kept.</param>
    /// <param name="bus">Where the audio activity comes from, and the quack is asked for.</param>
    /// <param name="time">The time, which media resumes by.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public AudioEffects(
        ISettingsProvider<EffectsSettings> store,
        IMessageBus bus,
        TimeProvider time,
        ILogger<AudioEffects> logger)
    {
        _time = time;
        _logger = logger;
        _settings = store.Load().Clone();
        _settings.Normalise();
        _store = store;
        _bus = bus;
        _subscription = bus.Subscribe<AudioActivityChanged>(OnAudioActivityChanged);
    }

    public EffectsSettings Settings
    {
        get
        {
            lock (_sync)
            {
                return _settings;
            }
        }
    }

    /// <summary>
    /// Pause Media: other apps' media pauses while the radio is busy. The effects own <paramref name="media"/>, and
    /// dispose it, if it is disposable, after resuming what they paused.
    /// </summary>
    public void EnableMediaPause(IMediaControl media)
    {
        if (_mediaPauser is not null)
        {
            return;
        }

        _media = media;
        _mediaPauser = new MediaPauser(media, this, _time, _logger);
        StartTimer();
    }

    /// <summary>Duck Discord: Discord's volume goes down while the radio is busy.</summary>
    public void EnableDiscordDuck(IAppVolume discord)
    {
        if (_ducker is not null)
        {
            return;
        }

        _ducker = new DiscordDucker(discord, this, _time, _logger);
        StartTimer();
    }

    // One timer for both effects: the resume delay, and Discord's checks
    void StartTimer() => _timer ??= _time.CreateTimer(_ => Tick(), null, TimeSpan.Zero, Interval);

    void OnAudioActivityChanged(AudioActivityChanged message)
    {
        lock (_sync)
        {
            _busy = message.Activity != AudioActivity.None;
        }
        // At once, rather than at the next tick
        Tick();
    }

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
        lock (_sync)
        {
            applied = settings.Clone();
            applied.Normalise();
            // An easter egg: 1 in 1000 times, turning Duck Discord on quacks
            quack = applied.DuckDiscord && !_settings.DuckDiscord && _quackDice.Next(1000) == 0;
            _settings = applied;
            // Under the lock, so the settings are published in the order they changed
            _bus.Publish(new EffectsSettingsChanged(applied.Clone()));
        }
        _store.Save(applied);

        if (quack)
        {
            _bus.Publish(new PlayAlertTone(AlertTone.Quack));
        }

        return applied.Clone();
    }

    /// <summary>There is <see cref="AudioActivity"/>, as last published.</summary>
    public bool RadioBusy
    {
        get
        {
            lock (_sync)
            {
                return _busy;
            }
        }
    }

    /// <summary>
    /// Media plays again, and Discord's volume goes back (Windows would otherwise keep it low). Can be called more than
    /// once.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _subscription.Dispose();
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
