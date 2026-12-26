using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// Stops vatSys's Current Messages window from showing, and from collecting radio messages, and acknowledges the
/// radio messages the controller receives. Our Radio Messages window replaces it.
/// </summary>
/// <remarks>
/// Two handlers of Network.NewRadioMessage are removed while the extension runs: vatSys's main window's, which shows
/// the window, and the window's message list's, which adds the message to the list. Without the second, the list keeps
/// all the messages received while the extension runs, and shows them when the window next shows. vatSys keeps the
/// window in the non-public static field MMI.CurrentMessagesWindow. If a vatSys update changes these, the window is
/// simply left alone.
/// Acknowledging a message was the window's job (a click on it). A received message that is not acknowledged colours
/// the background of the aircraft's text label item (vatSys's, and the CPDLC plugin's), so without the window that
/// background would never go. Received messages are acknowledged as they arrive; on stop, those vatSys has not itself
/// acknowledged since (by closing a request) are unacknowledged again. Use on vatSys's UI thread only.
/// </remarks>
sealed class BuiltInCurrentMessagesWindow
{
    static readonly string[] HandlerOwners = ["vatsys.MainForm", "vatsys.RadioMessagesBox"];

    static readonly FieldInfo? CurrentMessagesWindowField =
        typeof(MMI).GetField("CurrentMessagesWindow", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    static readonly FieldInfo? NewRadioMessageField =
        typeof(Network).GetField(nameof(Network.NewRadioMessage), BindingFlags.Static | BindingFlags.NonPublic);

    readonly List<EventHandler<RadioMessageEventArgs>> _removedHandlers = [];

    // vatSys raises its message events on its network thread
    readonly object _acknowledgedLock = new();
    readonly HashSet<RadioMessage> _acknowledged = [];

    /// <summary>
    /// Hides the window, and stops vatSys from showing it or adding to it when a radio message comes in. Acknowledges
    /// the received messages, and those that come in from now on.
    /// </summary>
    public void Inhibit()
    {
        if (_removedHandlers.Count == 0)
        {
            foreach (var handler in GetHandlers())
            {
                Network.NewRadioMessage -= handler;
                _removedHandlers.Add(handler);
            }
        }

        Network.NewRadioMessage += OnNewRadioMessage;
        Network.RadioMessageAcknowledged += OnRadioMessageAcknowledged;
        foreach (var message in Network.GetRadioMessages ?? [])
        {
            Acknowledge(message);
        }

        if (CurrentMessagesWindowField?.GetValue(null) is Form { IsDisposed: false, Visible: true } window)
        {
            window.Hide();
        }
    }

    /// <summary>
    /// When the extension stops: lets vatSys show the window and add to it again, and unacknowledges the messages
    /// acknowledged here. The messages received while the extension ran are not added.
    /// </summary>
    public void Restore()
    {
        foreach (var handler in _removedHandlers)
        {
            // A handler on a closed window must not be called
            if (handler.Target is Control { IsDisposed: true })
            {
                continue;
            }

            Network.NewRadioMessage += handler;
        }

        _removedHandlers.Clear();

        Network.NewRadioMessage -= OnNewRadioMessage;
        Network.RadioMessageAcknowledged -= OnRadioMessageAcknowledged;

        lock (_acknowledgedLock)
        {
            foreach (var message in _acknowledged)
            {
                message.Acknowledged = false;
            }

            _acknowledged.Clear();
        }
    }

    void OnNewRadioMessage(object? sender, RadioMessageEventArgs e) => Acknowledge(e.Changed);

    // vatSys acknowledged it itself (the controller closed the request), so it stays acknowledged on stop
    void OnRadioMessageAcknowledged(object? sender, RadioMessageEventArgs e)
    {
        lock (_acknowledgedLock)
        {
            _acknowledged.Remove(e.Changed);
        }
    }

    // Only received messages: the controller's own are acknowledged by the pilot's reply, which vatSys matches to them
    void Acknowledge(RadioMessage? message)
    {
        if (message is null || message.Sent || message.Acknowledged)
        {
            return;
        }

        lock (_acknowledgedLock)
        {
            message.Acknowledged = true;
            _acknowledged.Add(message);
        }
    }

    // The handlers that show the window and add to its list
    static IEnumerable<EventHandler<RadioMessageEventArgs>> GetHandlers()
    {
        if (NewRadioMessageField?.GetValue(null) is not EventHandler<RadioMessageEventArgs> handlers)
        {
            return [];
        }

        return handlers.GetInvocationList()
            .OfType<EventHandler<RadioMessageEventArgs>>()
            .Where(h => h.Target is not null && HandlerOwners.Contains(h.Target.GetType().FullName))
            .ToList();
    }
}
