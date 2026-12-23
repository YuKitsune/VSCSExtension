using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Capture.Messages;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Core.Alerts;

/// <summary>A station that blocked the controller's transmission: who, and on which frequency.</summary>
public sealed record BlockedTransmission(string Callsign, string Where);

/// <summary>Whether the controller is being blocked, or was a moment ago.</summary>
/// <param name="Transmission">Who blocked the controller's last transmission, until <see cref="BlockedAlert.ReportFor"/>
/// after it ended; otherwise null.</param>
/// <param name="Frequencies">The frequencies on which the controller is being blocked right now.</param>
public sealed record BlockedState(BlockedTransmission? Transmission, IReadOnlyList<uint> Frequencies);

/// <summary>The alerts' part of the state the UI loads when it connects.</summary>
public sealed record AlertsSnapshot(BlockedState Blocked, AlertSettings Settings);

/// <summary>
/// The alerts: Blocked, when a station blocks the controller's transmission, and the tones for it and for handoffs.
/// </summary>
/// <remarks>
/// It hears from the bus when the controller is blocked (<see cref="BlockingStarted"/>, from capture), and vatSys's
/// handoffs (<see cref="HandoffsSeen"/>, <see cref="HandoffRefused"/>), and plays the tones for them. Publishes
/// <see cref="BlockedChanged"/> and <see cref="AlertSettingsChanged"/>. Thread-safe.
/// </remarks>
public sealed class AlertService : IStartable, IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    readonly IMessageBus _bus;
    readonly ISettingsProvider<AlertSettings> _store;
    readonly ILogger _logger;
    readonly object _settingsSync = new();
    readonly BlockedAlert _blocked = new();
    readonly HandoffTracker _handoffs = new(); // on the bus loop only
    readonly TimeProvider _time;
    readonly IDisposable[] _subscriptions;
    readonly Dictionary<uint, int> _blockingOn = []; // receivers blocked on each frequency, under _blockingSync
    bool _reported; // Blocked was reported in this transmission, under _blockingSync
    bool _transmitting; // the controller is transmitting, under _blockingSync
    readonly object _blockingSync = new();
    AlertSettings _settings;
    ITimer? _timer;

    /// <param name="store">Where the settings are kept.</param>
    /// <param name="output">Where the tones play.</param>
    /// <param name="bus">Where the blocking and the controller's transmissions come from, tones are asked for, and
    /// Blocked, the settings and the tones playing are published.</param>
    /// <param name="time">The time, which Blocked ends by.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public AlertService(
        ISettingsProvider<AlertSettings> store,
        IAlertOutput output,
        IMessageBus bus,
        TimeProvider time,
        ILogger<AlertService> logger)
    {
        _time = time;
        _settings = store.Load().Clone();
        _settings.Normalise();
        _store = store;
        _bus = bus;
        _logger = logger;
        Tones = new AlertPlayer(output, bus, time, logger);
        _subscriptions =
        [
            bus.Subscribe<BlockingStarted>(OnBlockingStarted),
            bus.Subscribe<BlockingEnded>(m => CountBlocking(m.FrequencyHz, -1)),
            bus.Subscribe<PlayAlertTone>(m => Tones.Play(m.Tone)),
            bus.Subscribe<HandoffsSeen>(OnHandoffsSeen),
            bus.Subscribe<HandoffRefused>(_ =>
            {
                if (Settings.HandoffAlert) { Tones.Play(AlertTone.Refused); } }),
            bus.Subscribe<AfvDisconnected>(_ => _blocked.Reset()),
            bus.Subscribe<NetworkDisconnected>(_ => _blocked.Reset()),
            bus.Subscribe<OwnTransmissionStarted>(_ => OnOwnTransmissionStarted()),
            bus.Subscribe<OwnTransmissionEnded>(_ => OnOwnTransmissionEnded()),
        ];
    }

    public AlertSettings Settings
    {
        get
        {
            lock (_settingsSync)
            {
                return _settings;
            }
        }
    }

    // The handoff and Blocked tones
    AlertPlayer Tones { get; }

    /// <summary>Starts publishing Blocked about five times a second: it ends by itself, and the frequencies being blocked
    /// change.</summary>
    public void Start() =>
        _timer ??= _time.CreateTimer(_ => PublishBlocked(), null, TickInterval, TickInterval);

    public AlertsSnapshot GetSnapshot() => new(GetBlocked(), GetSettings());

    public AlertSettings GetSettings() => Settings.Clone();

    public AlertSettings UpdateSettings(AlertSettings settings)
    {
        var applied = settings.Clone();
        applied.Normalise();
        lock (_settingsSync)
        {
            _settings = applied;
            // Under the lock, so the settings are published in the order they changed
            _bus.Publish(new AlertSettingsChanged(applied.Clone()));
        }

        _store.Save(applied);
        return applied.Clone();
    }

    public BlockedState GetBlocked()
    {
        BlockedTransmission? transmission = null;
        if (_blocked.Current(Now()) is { } current)
        {
            transmission = new BlockedTransmission(current.Callsign, current.Where);
        }

        uint[] frequencies;
        lock (_blockingSync)
        {
            frequencies = _blockingOn.Keys.OrderBy(f => f).ToArray();
        }

        return new BlockedState(transmission, frequencies);
    }

    // The first station to block a transmission is reported: with a Blocked tone, it plays now if
    // its timing is During, otherwise when the controller's transmission ends.
    void OnBlockingStarted(BlockingStarted message)
    {
        bool first, transmitting;
        lock (_blockingSync)
        {
            Count(message.FrequencyHz, 1);
            first = !_reported;
            _reported = true;
            transmitting = _transmitting;
        }
        if (!first)
        {
            return;
        }

        _logger.LogInformation("blocked transmission caught");
        var releasedAlready = _blocked.Report(
            message.Callsign, FrequencyFormat.Megahertz(message.FrequencyHz), transmitting, Now());
        var tone = Settings.BlockedTone;
        if (tone == BlockedTone.During || (tone == BlockedTone.After && releasedAlready))
        {
            Tones.Play(AlertTone.Blocked);
        }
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
        lock (_blockingSync)
        {
            Count(frequencyHz, change);
        }
    }

    // Under _blockingSync
    void Count(uint frequencyHz, int change)
    {
        _blockingOn.TryGetValue(frequencyHz, out var count);
        count += change;
        if (count > 0)
        {
            _blockingOn[frequencyHz] = count;
        }
        else
        {
            _blockingOn.Remove(frequencyHz);
        }
    }

    // A new transmission: its first blocker is reported
    void OnOwnTransmissionStarted()
    {
        lock (_blockingSync)
        {
            _transmitting = true;
            _reported = false;
        }
    }

    void OnOwnTransmissionEnded()
    {
        lock (_blockingSync)
        {
            _transmitting = false;
        }

        var blocked = _blocked.TransmitEnded(Now());
        if (blocked && Settings.BlockedTone == BlockedTone.After)
        {
            Tones.Play(AlertTone.Blocked);
        }
    }

    void PublishBlocked() => _bus.Publish(new BlockedChanged(GetBlocked()));

    DateTime Now() => _time.GetUtcNow().UtcDateTime;

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _timer?.Dispose();
        Tones.Dispose();
    }
}
