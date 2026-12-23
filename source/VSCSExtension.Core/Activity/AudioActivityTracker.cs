using VSCSExtension.Core.Activity.Messages;
using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback.Messages;
using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.Core.Activity;

/// <summary>
/// Folds what the other modules say has started and ended into one <see cref="AudioActivity"/>, and publishes
/// <see cref="AudioActivityChanged"/> when it changes. Subscribes when it is made, so make it before anything starts.
/// </summary>
public sealed class AudioActivityTracker : IDisposable
{
    readonly IMessageBus _bus;
    readonly object _sync = new();
    readonly IDisposable[] _subscriptions;

    // The frequencies a transmission is being received on
    readonly HashSet<uint> _receiving = [];
    AudioActivity _activity;

    public AudioActivityTracker(IMessageBus bus)
    {
        _bus = bus;
        _subscriptions =
        [
            bus.Subscribe<IncomingTransmissionStarted>(m => Receiving(() => _receiving.Add(m.FrequencyHz))),
            bus.Subscribe<IncomingTransmissionEnded>(m => Receiving(() => _receiving.Remove(m.FrequencyHz))),
            bus.Subscribe<OwnTransmissionStarted>(_ => Set(AudioActivity.Transmitting, true)),
            bus.Subscribe<OwnTransmissionEnded>(_ => Set(AudioActivity.Transmitting, false)),
            bus.Subscribe<LineCallStarted>(_ => Set(AudioActivity.LineCall, true)),
            bus.Subscribe<LineCallEnded>(_ => Set(AudioActivity.LineCall, false)),
            bus.Subscribe<LineAudioStarted>(_ => Set(AudioActivity.LineAudio, true)),
            bus.Subscribe<LineAudioEnded>(_ => Set(AudioActivity.LineAudio, false)),
            bus.Subscribe<ReplayStarted>(_ => Set(AudioActivity.Replay, true)),
            bus.Subscribe<ReplayEnded>(_ => Set(AudioActivity.Replay, false)),
            bus.Subscribe<AlertToneStarted>(_ => Set(AudioActivity.Tone, true)),
            bus.Subscribe<AlertToneEnded>(_ => Set(AudioActivity.Tone, false)),
        ];
    }

    /// <summary>The activity now.</summary>
    public AudioActivity Activity
    {
        get
        {
            lock (_sync)
            {
                return _activity;
            }
        }
    }

    void Set(AudioActivity flag, bool on)
    {
        lock (_sync)
        {
            Become(on ? _activity | flag : _activity & ~flag);
        }
    }

    void Receiving(Action change)
    {
        lock (_sync)
        {
            change();
            Set(AudioActivity.Receiving, _receiving.Count > 0);
        }
    }

    // Under _sync
    void Become(AudioActivity activity)
    {
        if (activity == _activity)
        {
            return;
        }

        _activity = activity;
        _bus.Publish(new AudioActivityChanged(activity));
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
    }
}
