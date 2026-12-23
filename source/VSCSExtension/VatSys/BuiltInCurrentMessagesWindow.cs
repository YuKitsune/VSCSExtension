using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// Stops vatSys's Current Messages window from showing, and from collecting radio messages. Our Radio Messages window
/// replaces it.
/// </summary>
/// <remarks>
/// Two handlers of Network.NewRadioMessage are removed while the extension runs: vatSys's main window's, which shows
/// the window, and the window's message list's, which adds the message to the list. Without the second, the list keeps
/// all the messages received while the extension runs, and shows them when the window next shows. vatSys keeps the
/// window in the non-public static field MMI.CurrentMessagesWindow. If a vatSys update changes these, the window is
/// simply left alone. Use on vatSys's UI thread only.
/// </remarks>
sealed class BuiltInCurrentMessagesWindow
{
    static readonly string[] HandlerOwners = ["vatsys.MainForm", "vatsys.RadioMessagesBox"];

    static readonly FieldInfo? CurrentMessagesWindowField =
        typeof(MMI).GetField("CurrentMessagesWindow", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    static readonly FieldInfo? NewRadioMessageField =
        typeof(Network).GetField(nameof(Network.NewRadioMessage), BindingFlags.Static | BindingFlags.NonPublic);

    readonly List<EventHandler<RadioMessageEventArgs>> _removedHandlers = [];

    /// <summary>
    /// Hides the window, and stops vatSys from showing it or adding to it when a radio message comes in.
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

        if (CurrentMessagesWindowField?.GetValue(null) is Form { IsDisposed: false, Visible: true } window)
        {
            window.Hide();
        }
    }

    /// <summary>
    /// When the extension stops: lets vatSys show the window and add to it again. The messages received while the
    /// extension ran are not added.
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
