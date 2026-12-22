using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Core.Radio;

/// <summary>Sends text on frequencies, as the controller's radio does.</summary>
public interface IFrequencyText
{
    /// <summary>
    /// Sends <paramref name="message"/> on <paramref name="frequenciesHz"/>. Call on the provider's thread (vatSys's UI
    /// thread). Throws, with a message for the controller, if it cannot.
    /// </summary>
    void Send(IReadOnlyList<uint> frequenciesHz, string message);
}

/// <summary>Radio Messages as its window shows it.</summary>
/// <param name="Title">The window's title, with the frequencies the controller receives on.</param>
/// <param name="CanSend">The controller may send: only a controller may, not an observer.</param>
/// <param name="Addressee">The callsign a message is addressed to, or null.</param>
public sealed record RadioMessagesState(string Title, bool CanSend, string? Addressee);

/// <summary>
/// Radio Messages, the text chat with the pilots on the controller's frequencies: what its window shows (the title,
/// whether the controller may send, and who a message is addressed to), and sending. The window shows the messages,
/// and tells this which aircraft is selected.
/// </summary>
/// <remarks>
/// It follows <see cref="SessionChanged"/> and <see cref="RadioStationsChanged"/>, and publishes
/// <see cref="RadioMessagesChanged"/> when they change what the window shows. Thread-safe.
/// </remarks>
public sealed class RadioMessageService : IDisposable
{
    public const string Title = "Radio Messages";

    readonly IFrequencyText _text;
    readonly IMessageBus _bus;
    readonly IDisposable[] _subscriptions;
    readonly object _sync = new();
    SessionInfo _session = new(false, null);
    IReadOnlyList<RadioStation> _stations = [];
    string? _selected;
    bool _dismissed;

    public RadioMessageService(IFrequencyText text, IMessageBus bus)
    {
        _text = text;
        _bus = bus;
        _subscriptions =
        [
            bus.Subscribe<SessionChanged>(m => Change(() =>
            {
                // A track still selected when the controller connects or disconnects is not an aircraft to talk to
                if (m.Session.Connected != _session.Connected) _dismissed = true;
                _session = m.Session;
            })),
            bus.Subscribe<RadioStationsChanged>(m => Change(() => _stations = m.Stations)),
        ];
    }

    public RadioMessagesState State
    {
        get
        {
            lock (_sync)
            {
                // The frequencies with RX on, in the order of the VSCS: "Radio Messages - 118.500 / 124.200". Not Guard
                // or Unicom: text sent on them goes out on the controller's own frequency (their alias).
                var frequencies = _stations.Where(s => s.Receive && s.Special is null)
                    .Select(s => FrequencyFormat.Megahertz(s.Frequency))
                    .Distinct().ToList();
                var title = frequencies.Count > 0 ? $"{Title} - {string.Join(" / ", frequencies)}" : Title;
                var addressee = _dismissed || !_session.Connected ? null : _selected;
                return new RadioMessagesState(title, _session.CanTransmit, addressee);
            }
        }
    }

    /// <summary>
    /// The aircraft selected now (its callsign), or none. A new selection brings back a dismissed one.
    /// </summary>
    public void Select(string? callsign)
    {
        lock (_sync)
        {
            _selected = string.IsNullOrWhiteSpace(callsign) ? null : callsign!.Trim().ToUpperInvariant();
            _dismissed = false;
        }
    }

    /// <summary>The controller dismissed the addressee: none until the selection changes.</summary>
    public void Dismiss()
    {
        lock (_sync) _dismissed = true;
    }

    /// <summary>
    /// Sends what the controller typed, addressed to the selected aircraft, on every frequency transmitting, as
    /// vatSys's VSCS did. Returns false if there is nothing to send, or the controller may not. Throws, with a message
    /// for the controller, if it cannot be sent. Call on the provider's thread.
    /// </summary>
    public bool Send(string typed)
    {
        var text = typed.Trim();
        IReadOnlyList<uint> frequencies;
        RadioMessagesState state;
        lock (_sync)
        {
            state = State;
            frequencies = _stations.Where(s => s.Transmit).Select(s => s.Frequency).Distinct().ToList();
        }

        if (text.Length == 0 || !state.CanSend) return false;
        if (frequencies.Count == 0)
            throw new InvalidOperationException("Cannot broadcast text. Not transmitting on any frequencies");

        _text.Send(frequencies, FrequencyText.AddressTo(text, state.Addressee));
        return true;
    }

    // On the bus loop
    void Change(Action change)
    {
        RadioMessagesState state;
        lock (_sync)
        {
            change();
            state = State;
        }

        _bus.Publish(new RadioMessagesChanged(state));
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
    }
}
