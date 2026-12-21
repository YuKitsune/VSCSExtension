using VSCSExtension.Core.Radio;

namespace VSCSExtension.Core.Alerts;

/// <summary>A station that called over the controller's transmission: who, and on which frequency.</summary>
public sealed record BlockedCall(string Callsign, string Where);

/// <summary>Blocked (overtransmission), as the UI shows it.</summary>
/// <param name="Call">Who called over the controller, while the SAY AGAIN key should show BLOCKED; otherwise null.</param>
/// <param name="Frequencies">The frequencies being called on over the controller right now (they flash red).</param>
public sealed record BlockedState(BlockedCall? Call, IReadOnlyList<uint> Frequencies);

/// <summary>The alerts' part of the state the UI loads when it connects.</summary>
public sealed record AlertsSnapshot(BlockedState Blocked, AlertSettings Settings);

/// <summary>
/// The alerts: Blocked, when a station calls over the controller's transmission, and the tones for it and for handoffs.
/// </summary>
/// <remarks>
/// The extension tells it of calls over the controller (<see cref="OnCalledOver"/>, from vatSys's audio) and plays the
/// handoff tones through <see cref="Tones"/>. Thread-safe.
/// </remarks>
public sealed class AlertService : IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    readonly IRadioProvider _radio;
    readonly Action<AlertSettings> _save;
    readonly object _settingsSync = new();
    readonly OverYouAlert _blocked = new();
    AlertSettings _settings;
    Timer? _timer;

    /// <param name="settings">The saved settings.</param>
    /// <param name="save">Saves the settings after a change.</param>
    /// <param name="output">Where the tones play.</param>
    /// <param name="radio">The controller's radio: Blocked ends when push to talk is let go.</param>
    public AlertService(AlertSettings settings, Action<AlertSettings> save, IAlertOutput output, IRadioProvider radio)
    {
        _settings = settings.Clone();
        _settings.Normalise();
        _save = save;
        _radio = radio;
        Tones = new AlertPlayer(output);
        _radio.TransmittingChanged += OnTransmittingChanged;
    }

    public AlertSettings Settings
    {
        get
        {
            lock (_settingsSync) return _settings;
        }
    }

    /// <summary>The handoff and Blocked tones.</summary>
    public AlertPlayer Tones { get; }

    /// <summary>
    /// Raised about five times a second (Blocked ends by itself, and the frequencies called over change), and when it
    /// changes. Can be raised on any thread.
    /// </summary>
    public event EventHandler? BlockedChanged;

    /// <summary>Raised when the settings change. Can be raised on any thread.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Starts keeping Blocked up to date.</summary>
    public void Start() => _timer ??= new Timer(_ => BlockedChanged?.Invoke(this, EventArgs.Empty), null, TickInterval, TickInterval);

    public AlertsSnapshot GetSnapshot() => new(GetBlocked(), GetSettings());

    public AlertSettings GetSettings() => Settings.Clone();

    public AlertSettings UpdateSettings(AlertSettings settings)
    {
        var applied = settings.Clone();
        applied.Normalise();
        lock (_settingsSync) _settings = applied;

        try
        {
            _save(applied);
        }
        catch (Exception ex)
        {
            ExtensionLog.UserError("The alert settings could not be saved.", ex);
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
        BlockedChanged?.Invoke(this, EventArgs.Empty);
        return applied.Clone();
    }

    public BlockedState GetBlocked()
    {
        if (!Settings.ShowBlocked) return new BlockedState(null, []);

        BlockedCall? call = null;
        if (_blocked.Current(DateTime.UtcNow) is { } current) call = new BlockedCall(current.Callsign, current.Where);

        IReadOnlyList<uint> frequencies = [];
        try
        {
            frequencies = _radio.CalledOverFrequencies();
        }
        catch (Exception ex)
        {
            ExtensionLog.Warn("blocked frequencies failed: " + ex.GetType().Name);
        }

        return new BlockedState(call, frequencies);
    }

    /// <summary>
    /// A station called over the controller's transmission (on the audio thread, once a transmission). With a Blocked
    /// tone, it plays now if its timing is During, otherwise when the controller lets go of push to talk.
    /// </summary>
    public void OnCalledOver(uint frequencyHz, string? callsign, bool stillTransmitting)
    {
        ExtensionLog.Info("call over your transmission caught");
        var releasedAlready = _blocked.Report(callsign ?? "?", FrequencyFormat.Megahertz(frequencyHz), stillTransmitting, DateTime.UtcNow);
        var tone = Settings.BlockedTone;
        if (tone == BlockedTone.During || (tone == BlockedTone.After && releasedAlready)) Tones.Play(AlertTone.OverYou);
    }

    /// <summary>Forgets Blocked (on disconnect).</summary>
    public void Reset() => _blocked.Reset();

    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        if (_radio.Transmitting) return;
        var blocked = _blocked.TransmitEnded(DateTime.UtcNow);
        if (blocked && Settings.BlockedTone == BlockedTone.After) Tones.Play(AlertTone.OverYou);
    }

    public void Dispose()
    {
        _radio.TransmittingChanged -= OnTransmittingChanged;
        _timer?.Dispose();
    }
}
