using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Capture.Messages;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Core.Alerts;

/// <summary>A station that blocked the controller's transmission: who, and on which frequency.</summary>
public sealed record BlockedTransmission(string Callsign, string Where);

/// <summary>Blocked, as the UI shows it.</summary>
/// <param name="Transmission">Who blocked the controller, while the SAY AGAIN key should show BLOCKED; otherwise null.</param>
/// <param name="Frequencies">The frequencies on which the controller is being blocked right now (they flash red).</param>
public sealed record BlockedState(BlockedTransmission? Transmission, IReadOnlyList<uint> Frequencies);

/// <summary>The alerts' part of the state the UI loads when it connects.</summary>
public sealed record AlertsSnapshot(BlockedState Blocked, AlertSettings Settings);

/// <summary>
/// The alerts: Blocked, when a station blocks the controller's transmission, and the tones for it and for handoffs.
/// </summary>
/// <remarks>
/// It hears from the bus when the controller is blocked (<see cref="BlockingStarted"/>, from capture), and what vatSys
/// shows of handoffs (<see cref="HandoffsSeen"/>, <see cref="HandoffRefused"/>), and plays the tones for them. Thread-safe.
/// </remarks>
public sealed class AlertService : IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    readonly IRadioProvider _radio;
    readonly ISettingsProvider<AlertSettings> _store;
    readonly ILogger _logger;
    readonly object _settingsSync = new();
    readonly BlockedAlert _blocked = new();
    readonly HandoffTracker _handoffs = new(); // on the bus loop only
    readonly TimeProvider _time;
    readonly IDisposable[] _subscriptions;
    readonly Dictionary<uint, int> _blockingOn = []; // receivers blocked on each frequency, under _blockingSync
    bool _reported; // Blocked was reported in this transmission, under _blockingSync
    readonly object _blockingSync = new();
    AlertSettings _settings;
    ITimer? _timer;

    /// <param name="store">Where the settings are kept.</param>
    /// <param name="output">Where the tones play.</param>
    /// <param name="radio">The controller's radio: Blocked ends when push to talk is let go.</param>
    /// <param name="bus">Where the blocking comes from, tones are asked for, and the tones playing are published.</param>
    /// <param name="time">The time, which Blocked ends by.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public AlertService(
        ISettingsProvider<AlertSettings> store,
        IAlertOutput output,
        IRadioProvider radio,
        IMessageBus bus,
        TimeProvider time,
        ILogger<AlertService> logger)
    {
        _time = time;
        _settings = store.Load().Clone();
        _settings.Normalise();
        _store = store;
        _radio = radio;
        _logger = logger;
        Tones = new AlertPlayer(output, bus, time, logger);
        _radio.TransmittingChanged += OnTransmittingChanged;
        _subscriptions =
        [
            bus.Subscribe<BlockingStarted>(OnBlockingStarted),
            bus.Subscribe<BlockingEnded>(m => CountBlocking(m.FrequencyHz, -1)),
            bus.Subscribe<PlayAlertTone>(m => Tones.Play(m.Tone)),
            bus.Subscribe<HandoffsSeen>(OnHandoffsSeen),
            bus.Subscribe<HandoffRefused>(_ =>
            {
                if (Settings.HandoffAlert) Tones.Play(AlertTone.Refused);
            }),
            bus.Subscribe<AfvDisconnected>(_ => _blocked.Reset()),
            bus.Subscribe<NetworkDisconnected>(_ => _blocked.Reset()),
        ];
    }

    public AlertSettings Settings
    {
        get
        {
            lock (_settingsSync) return _settings;
        }
    }

    // The handoff and Blocked tones
    AlertPlayer Tones { get; }

    /// <summary>
    /// Raised about five times a second (Blocked ends by itself, and the frequencies being blocked change), and when it
    /// changes. Can be raised on any thread.
    /// </summary>
    public event EventHandler? BlockedChanged;

    /// <summary>Raised when the settings change. Can be raised on any thread.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Starts keeping Blocked up to date.</summary>
    public void Start() =>
        _timer ??= _time.CreateTimer(_ => BlockedChanged?.Invoke(this, EventArgs.Empty), null, TickInterval, TickInterval);

    public AlertsSnapshot GetSnapshot() => new(GetBlocked(), GetSettings());

    public AlertSettings GetSettings() => Settings.Clone();

    public AlertSettings UpdateSettings(AlertSettings settings)
    {
        var applied = settings.Clone();
        applied.Normalise();
        lock (_settingsSync) _settings = applied;
        _store.Save(applied);

        SettingsChanged?.Invoke(this, EventArgs.Empty);
        BlockedChanged?.Invoke(this, EventArgs.Empty);
        return applied.Clone();
    }

    public BlockedState GetBlocked()
    {
        if (!Settings.ShowBlocked) return new BlockedState(null, []);

        BlockedTransmission? transmission = null;
        if (_blocked.Current(Now()) is { } current) transmission = new BlockedTransmission(current.Callsign, current.Where);

        uint[] frequencies;
        lock (_blockingSync) frequencies = _blockingOn.Keys.OrderBy(f => f).ToArray();

        return new BlockedState(transmission, frequencies);
    }

    // The first station to block a transmission is reported: with a Blocked tone, it plays now if
    // its timing is During, otherwise when the controller lets go of push to talk.
    void OnBlockingStarted(BlockingStarted message)
    {
        bool first;
        lock (_blockingSync)
        {
            Count(message.FrequencyHz, 1);
            first = !_reported;
            _reported = true;
        }
        if (!first) return;

        _logger.LogInformation("blocked transmission caught");
        var releasedAlready = _blocked.Report(
            message.Callsign, FrequencyFormat.Megahertz(message.FrequencyHz), _radio.Transmitting, Now());
        var tone = Settings.BlockedTone;
        if (tone == BlockedTone.During || (tone == BlockedTone.After && releasedAlready)) Tones.Play(AlertTone.Blocked);
    }

    // Handoff Alert: a tone when a handoff to the controller starts (and again while it waits), and when one from them is
    // accepted
    void OnHandoffsSeen(HandoffsSeen message)
    {
        var settings = Settings;
        foreach (var e in _handoffs.Update(message.Tracks, Now(), settings.HandoffAlert, settings.HandoffRepeat()))
        {
            Tones.Play(e == HandoffEvent.Accepted ? AlertTone.Accepted : AlertTone.Incoming);
        }
    }

    void CountBlocking(uint frequencyHz, int change)
    {
        lock (_blockingSync) Count(frequencyHz, change);
    }

    // Under _blockingSync
    void Count(uint frequencyHz, int change)
    {
        _blockingOn.TryGetValue(frequencyHz, out var count);
        count += change;
        if (count > 0) _blockingOn[frequencyHz] = count;
        else _blockingOn.Remove(frequencyHz);
    }


    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        if (_radio.Transmitting)
        {
            // A new transmission: its first blocker is reported
            lock (_blockingSync) _reported = false;
            return;
        }

        var blocked = _blocked.TransmitEnded(Now());
        if (blocked && Settings.BlockedTone == BlockedTone.After) Tones.Play(AlertTone.Blocked);
    }

    DateTime Now() => _time.GetUtcNow().UtcDateTime;

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _radio.TransmittingChanged -= OnTransmittingChanged;
        _timer?.Dispose();
        Tones.Dispose();
    }
}
