using System.Windows.Forms;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radio;
using VSCSExtension.VatSys;
using vatsys;
using vatsys.Plugin;
using VatSysExtensions.Core;

namespace VSCSExtension.Windows;

/// <summary>
/// The windows: ours (the VSCS and its Radio Messages); vatSys's own VSCS, which ours hides; vatSys's Current Messages,
/// which our Radio Messages replaces; and the two toggles in vatSys's Windows menu. Use on vatSys's UI thread.
/// </summary>
sealed class WindowManager(
    ExtensionSettings settings,
    VscsWindowController windowController,
    RadioMessageService chat,
    IMessageBus bus,
    IErrorWindow errorWindow)
{
    // The actions that undo what Start did, in the opposite order
    readonly Stack<Action> _stopActions = new();

    readonly BuiltInVscsWindow _builtInVscs = new();
    readonly BuiltInCurrentMessagesWindow _builtInCurrentMessages = new();
    string _url = "";
    VscsBrowserWindow? _window;
    RadioMessagesWindow? _chatWindow;
    ToolStripMenuItem? _extensionMenuItem;
    ToolStripMenuItem? _builtInMenuItem;

    // The controller showed vatSys's VSCS from the menu: leave it showing
    bool _showBuiltInVscs;
    bool _stopped;

    /// <summary>
    /// Adds the menu items, and opens our VSCS, showing the UI at <paramref name="url"/>, if the settings say to.
    /// </summary>
    public void Start(string url)
    {
        _url = url;
        InhibitCurrentMessages();
        AddMenuItems();
        _stopActions.Push(CloseWindow);
        if (settings.OpenOnStart)
        {
            // The plugin starts while vatSys is still starting, before its main window shows
            VatSysMainForm.WhenShown(() =>
            {
                if (!_stopped)
                {
                    OpenWindow();
                }
            });
        }
    }

    /// <summary>Closes the windows, gives vatSys its VSCS back, and takes the menu items away.</summary>
    public void Stop()
    {
        _stopped = true;
        while (_stopActions.Count > 0)
        {
            _stopActions.Pop()();
        }
    }

    // Our Radio Messages replaces vatSys's Current Messages, so vatSys must not show it while the extension runs
    void InhibitCurrentMessages()
    {
        try
        {
            _builtInCurrentMessages.Inhibit();
        }
        catch (Exception ex)
        {
            errorWindow.Show($"Cannot hide vatSys's Current Messages: {ex.Message}");
        }

        _stopActions.Push(_builtInCurrentMessages.Restore);
    }

    // Two toggles in vatSys's Windows menu: our VSCS (with its Radio Messages), and vatSys's own, which is only hidden,
    // never replaced. Ticked while showing.
    void AddMenuItems()
    {
        _extensionMenuItem = new ToolStripMenuItem("VSCS Extension");
        _extensionMenuItem.Click += (_, _) => ToggleWindow();

        _builtInMenuItem = new ToolStripMenuItem("Default VSCS");
        _builtInMenuItem.Click += (_, _) => ToggleBuiltInVscs();

        foreach (var item in new[] { _extensionMenuItem, _builtInMenuItem })
        {
            MMI.AddCustomMenuItem(new CustomToolStripMenuItem(
                CustomToolStripMenuItemWindowType.Main,
                CustomToolStripMenuItemCategory.Windows,
                item));
            _stopActions.Push(() => item.Owner?.Items.Remove(item));
        }

        _builtInVscs.VisibleChanged += OnWindowVisibleChanged;
        _stopActions.Push(() => _builtInVscs.VisibleChanged -= OnWindowVisibleChanged);
        UpdateMenuItems();
    }

    void OnWindowVisibleChanged(object? sender, EventArgs e)
    {
        UpdateMenuItems();
    }

    void UpdateMenuItems()
    {
        if (_extensionMenuItem is not null)
        {
            _extensionMenuItem.Checked = _window is { IsDisposed: false, Visible: true };
        }

        if (_builtInMenuItem is not null)
        {
            _builtInMenuItem.Checked = _builtInVscs.Visible;
        }
    }

    void ToggleWindow()
    {
        if (_window is { IsDisposed: false, Visible: true })
        {
            try
            {
                // Hidden, not closed: it keeps its calls and layout, and the toggle shows it again
                _chatWindow?.Hide();
                _window.Hide();
            }
            catch (Exception ex)
            {
                errorWindow.Show($"Cannot hide the VSCS: {ex.Message}");
            }
        }
        else
        {
            OpenWindow();
        }

        UpdateMenuItems();
    }

    void ToggleBuiltInVscs()
    {
        try
        {
            if (_builtInVscs.Visible)
            {
                _showBuiltInVscs = false;
                _builtInVscs.Hide();
            }
            else
            {
                _showBuiltInVscs = true;
                _builtInVscs.Show();
            }
        }
        catch (Exception ex)
        {
            errorWindow.Show($"Cannot show or hide vatSys's VSCS: {ex.Message}");
        }

        UpdateMenuItems();
    }

    // Called from the menu item and vatSys's events, on the UI thread.
    // An exception that is not caught on the UI thread stops vatSys, so make sure you catch exceptions in any method
    // call from vatSys to your extension.
    void OpenWindow()
    {
        try
        {
            ShowWindow();
        }
        catch (Exception ex)
        {
            errorWindow.Show($"Cannot open the VSCS: {ex.Message}");
        }
    }

    void ShowWindow()
    {
        // Owned by vatSys's main window, like vatSys's own windows. A window without an owner goes behind the main
        // window (which usually fills the screen) whenever the main window is activated.
        var owner = VatSysMainForm.Get();

        if (_window is { IsDisposed: false })
        {
            // Hidden from the menu, or minimised
            if (!_window.Visible)
            {
                _window.Show();
            }

            if (_window.WindowState == FormWindowState.Minimized)
            {
                _window.WindowState = FormWindowState.Normal;
            }

            ShowChatWindow(owner);
            _window.Activate();
            return;
        }

        // ?desktop tells the UI that the window does the zooming, so it does not zoom itself as in a browser
        _window = new VscsBrowserWindow(_url + "?desktop", settings);
        _window.FormClosed += (_, _) =>
        {
            _window = null;
            windowController.Window = null;
            _builtInVscs.Restore();
            UpdateMenuItems();
        };
        _window.VisibleChanged += OnWindowVisibleChanged;
        windowController.Window = _window;

        // Ours replaces vatSys's VSCS unless the controller shows it from the menu. vatSys may create its window after
        // the extension starts (for example, when a profile loads), so try again whenever ours comes to the front.
        _window.Activated += (_, _) =>
        {
            if (!_showBuiltInVscs)
            {
                _builtInVscs.Hide();
            }
        };

        if (!_showBuiltInVscs)
        {
            _builtInVscs.Hide();
        }

        _window.WindowState = FormWindowState.Normal;
        if (owner is not null)
        {
            _window.Show(owner);
        }
        else
        {
            _window.Show();
        }

        MMI.EnsureWindowVisible(_window);
        ShowChatWindow(owner);
        _window.Activate();
    }

    // Radio Messages, which vatSys's VSCS window had, opens with ours: below it, the first time. Like the VSCS, it
    // cannot be closed.
    void ShowChatWindow(Form? owner)
    {
        if (_chatWindow is { IsDisposed: false })
        {
            if (!_chatWindow.Visible)
            {
                _chatWindow.Show();
            }

            if (_chatWindow.WindowState == FormWindowState.Minimized)
            {
                _chatWindow.WindowState = FormWindowState.Normal;
            }

            return;
        }

        _chatWindow = new RadioMessagesWindow(chat, bus);
        _chatWindow.FormClosed += (_, _) => _chatWindow = null;
        if (_window is not null)
        {
            _chatWindow.Location = new System.Drawing.Point(_window.Left, _window.Bottom);
        }

        if (owner is not null)
        {
            _chatWindow.Show(owner);
        }
        else
        {
            _chatWindow.Show();
        }

        MMI.EnsureWindowVisible(_chatWindow);
    }

    // Only when the extension stops
    void CloseWindow()
    {
        _chatWindow?.CloseWindow();
        _chatWindow = null;
        _window?.CloseWindow();
        _window = null;
        windowController.Window = null;
        _builtInVscs.Restore();
    }
}
