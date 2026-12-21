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
public sealed class AudioEffects : IDisposable
{
    static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    readonly IRadioProvider _radio;
    readonly CoordinationService _coordination;
    readonly PlaybackService _playback;
    readonly AlertService _alerts;
    readonly Action<EffectsSettings> _save;
    readonly Random _quackDice = new();
    readonly object _settingsSync = new();
    EffectsSettings _settings;
    MediaPauser? _mediaPauser;
    DiscordDucker? _ducker;
    bool _disposed;

    /// <param name="settings">The saved settings.</param>
    /// <param name="save">Saves the settings after a change.</param>
    /// <param name="radio">Receiving and transmitting make the radio busy.</param>
    /// <param name="coordination">An open line makes the radio busy.</param>
    /// <param name="playback">A replay makes the radio busy.</param>
    /// <param name="alerts">A tone makes the radio busy.</param>
    public AudioEffects(
        EffectsSettings settings,
        Action<EffectsSettings> save,
        IRadioProvider radio,
        CoordinationService coordination,
        PlaybackService playback,
        AlertService alerts)
    {
        _settings = settings.Clone();
        _settings.Normalise();
        _save = save;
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

    /// <summary>Pause Media: other apps' media pauses while the radio is busy.</summary>
    public void EnableMediaPause(IMediaControl media)
    {
        if (_mediaPauser is not null) return;
        _mediaPauser = new MediaPauser(media, () => Settings.PauseMedia, RadioBusy, () => Settings.MediaResumeDelay());
        _mediaPauser.Start(Interval);
    }

    /// <summary>Duck Discord: Discord's volume goes down while the radio is busy.</summary>
    public void EnableDiscordDuck(IAppVolume discord)
    {
        if (_ducker is not null) return;
        _ducker = new DiscordDucker(discord, () => Settings.DuckDiscord, RadioBusy, () => Settings.DuckPercent, () => Settings.MediaResumeDelay());
        _ducker.Start(Interval);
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

        try
        {
            _save(applied);
        }
        catch (Exception ex)
        {
            ExtensionLog.UserError("The effects settings could not be saved.", ex);
        }

        if (quack) _alerts.Tones.Play(AlertTone.Quack);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        return applied.Clone();
    }

    /// <summary>
    /// Receiving, transmitting, a line open, a replay playing (not paused), or a tone playing: other apps' media waits.
    /// </summary>
    public bool RadioBusy()
    {
        try
        {
            return _playback.Replaying
                   || _alerts.Tones.IsPlaying
                   || _radio.Receiving
                   || _radio.Transmitting
                   || _playback.LineAudio
                   || _coordination.GetLines().Any(l => l.Type is LineType.Hotline or LineType.Coldline && l.State == LineState.Connected);
        }
        catch (Exception ex)
        {
            ExtensionLog.Warn("busy check failed: " + ex.GetType().Name);
            return false;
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
        try
        {
            _mediaPauser?.Dispose();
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
