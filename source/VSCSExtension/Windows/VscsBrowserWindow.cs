using System.Drawing;
using System.Windows.Forms;
using CefSharp;
using CefSharp.WinForms;
using vatsys;
using VSCSExtension.Core.Remote;

namespace VSCSExtension.Windows;

/// <summary>
/// A vatSys window that shows the web UI, in the Chromium browser that vatSys ships (CefSharp).
/// vatSys starts CefSharp when it starts, so the window only has to create a browser.
/// </summary>
/// <remarks>
/// The VSCS replaces vatSys's own, so the controller can minimise it but not close it. Zooming resizes it.
/// </remarks>
sealed class VscsBrowserWindow : BaseForm
{
    // The size of the vacs client's window, which the UI is laid out for, at zoom 1
    static readonly Size BaseClientSize = new(1000, 753);
    static readonly Size NormalMinimumSize = new(320, 240);

    static readonly Size DefaultMiniSize = new(188, 100);

    // The settings' zoom keys change the zoom by this much, as in the vacs client
    const double ZoomStep = 0.05;
    const double MinZoom = 0.25;
    const double MaxZoom = 2.0;

    readonly ChromiumWebBrowser _browser;
    readonly ExtensionSettings _settings;
    bool _closeAllowed;
    Rectangle _boundsBeforeFullscreen;
    bool _settingFullscreenBounds;
    
    Rectangle _normalBounds;
    double _zoom;
    Rectangle? _miniBounds;

    public VscsBrowserWindow(string url, ExtensionSettings settings)
    {
        _settings = settings;
        _settings.Zoom = Clamp(_settings.Zoom);

        Text = "VSCS";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = Scale(BaseClientSize, _settings.Zoom);
        MinimumSize = NormalMinimumSize;

        // It closes only when the extension stops or vatSys exits
        HasCloseButton = false;
        SetTitleBarButtons(_settings.AlwaysOnTop);
        MiddleClickClose = false;
        HideOnClose = false;
        Resizeable = true;

        _browser = new ChromiumWebBrowser(url)
        {
            Dock = DockStyle.Fill,
            KeyboardHandler = new FullscreenKeyboardHandler(this),
            MenuHandler = new NoContextMenuHandler(),
        };

        // Chromium keeps the zoom for the page's host, but only once the browser exists, and a reload can reset it
        _browser.IsBrowserInitializedChanged += (_, _) => ApplyZoom();
        _browser.FrameLoadEnd += (_, e) =>
        {
            if (e.Frame.IsMain)
            {
                ApplyZoom();
            }
        };

        Controls.Add(_browser);
    }

    /// <summary>Closes the window. The only way to close it, other than vatSys exiting.</summary>
    public void CloseWindow()
    {
        _closeAllowed = true;
        Close();

        // If anything still kept it open, the window must not outlive the build that made it
        if (!IsDisposed)
        {
            Dispose();
        }
    }

    /// <summary>The current zoom, where 1 is the size of the vacs client.</summary>
    public double Zoom => _settings.Zoom;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);

        // vatSys's BaseForm cancels every close of a window without a close button unless vatSys is exiting, which
        // would keep an old build's window open after the extension reloads. So decide here: refuse Alt+F4 and the
        // like, and let any other close go ahead (the extension stopping, vatSys exiting, Windows shutting down).
        e.Cancel = !_closeAllowed && e.CloseReason == CloseReason.UserClosing;
    }

    /// <summary>Raised on the window's thread when the window goes in or out of full screen.</summary>
    public event Action<bool>? FullscreenChanged;

    /// <summary>The window fills its screen.</summary>
    public bool IsFullscreen { get; private set; }

    // Kept on top, the window has no Lower or Minimise keys: it stays where the controller can see it
    void SetTitleBarButtons(bool alwaysOnTop)
    {
        TopMost = alwaysOnTop;
        HasSendBackButton = !alwaysOnTop;
        HasMinimizeButton = !alwaysOnTop;
    }

    /// <summary>Raised on the window's thread when the window is kept on top, or no longer.</summary>
    public event Action<bool>? AlwaysOnTopChanged;

    /// <summary>
    /// Keeps the window above other windows, or not, and keeps that in the settings. Returns whether it is kept on top.
    /// Use on the window's thread.
    /// </summary>
    public bool SetAlwaysOnTop(bool alwaysOnTop)
    {
        if (alwaysOnTop == TopMost)
        {
            return TopMost;
        }

        SetTitleBarButtons(alwaysOnTop);
        InvalidateNonClient();

        // With no Minimise key, a minimised window would have no way back
        if (alwaysOnTop && WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        _settings.AlwaysOnTop = alwaysOnTop;
        try
        {
            _settings.Save();
        }
        catch (Exception)
        {
            // It still changes. It is only not kept for the next start.
        }

        AlwaysOnTopChanged?.Invoke(alwaysOnTop);
        return TopMost;
    }

    /// <summary>Changes the zoom, and keeps it in the settings. Returns the new zoom. Use on the window's thread.</summary>
    public double ChangeZoom(ZoomChange change)
    {
        var oldZoom = _settings.Zoom;
        var newZoom = Clamp(change switch
        {
            ZoomChange.Increase => oldZoom + ZoomStep,
            ZoomChange.Decrease => oldZoom - ZoomStep,
            _ => ExtensionSettings.DefaultZoom,
        });

        if (Math.Abs(newZoom - oldZoom) < 0.001)
        {
            return oldZoom;
        }

        _settings.Zoom = newZoom;
        try
        {
            _settings.Save();
        }
        catch (Exception)
        {
            // The zoom still changes. It is only not kept for the next start.
        }

        // The window grows and shrinks with the UI, so the UI keeps the same layout. Full screen keeps the screen's size.
        if (IsMini)
        {
            SizeMini(newZoom);
        }
        else if (WindowState == FormWindowState.Normal && !IsFullscreen)
        {
            ClientSize = Scale(ClientSize, newZoom / oldZoom);
        }

        ApplyZoom();
        return newZoom;
    }

    /// <summary>
    /// Makes the window fill the screen it is on, or puts it back where it was. Returns whether it is full screen.
    /// Use on the window's thread.
    /// </summary>
    public bool SetFullscreen(bool fullscreen)
    {
        if (fullscreen == IsFullscreen)
        {
            return IsFullscreen;
        }

        if (fullscreen)
        {
            SetMini(false);
        }

        _settingFullscreenBounds = true;
        try
        {
            if (fullscreen)
            {
                _boundsBeforeFullscreen = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                Bounds = _boundsBeforeFullscreen;
            }
        }
        finally
        {
            _settingFullscreenBounds = false;
        }

        IsFullscreen = fullscreen;
        FullscreenChanged?.Invoke(fullscreen);
        return fullscreen;
    }

    /// <summary>Raised on the window's thread when the window goes in or out of mini mode.</summary>
    public event Action<bool>? MiniChanged;

    /// <summary>The window is shrunk to one key, in mini mode.</summary>
    public bool IsMini { get; private set; }

    /// <summary>
    /// Shrinks the window to one key, where it was in mini mode the last time (the first time, where it is), or gives it
    /// back the size and place it had. Returns whether it is in mini mode. Use on the window's thread.
    /// </summary>
    public bool SetMini(bool mini)
    {
        if (mini == IsMini)
        {
            return IsMini;
        }

        if (mini)
        {
            SetFullscreen(false);
            
            // Remember the position and size of the window so we can restore it when we un-mini it
            _normalBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _zoom = _settings.Zoom;
            WindowState = FormWindowState.Normal;
            Resizeable = false;
            // Mini mode cannot be resized: its size always comes from the zoom, so only its place is kept
            SizeMini(_settings.Zoom);
            if (_miniBounds is { } miniBounds)
            {
                Location = miniBounds.Location;
            }
        }
        else
        {
            // Remember the position and size of the mini-window so we can put it back it when we minify it again
            _miniBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            MaximumSize = Size.Empty;
            MinimumSize = NormalMinimumSize;
            Resizeable = true;

            // Back where it was, at the size it had, grown or shrunk with any zoom since
            var factor = _settings.Zoom / _zoom;
            Bounds = new Rectangle(_normalBounds.Location, Scale(_normalBounds.Size, factor));
        }

        IsMini = mini;
        MiniChanged?.Invoke(mini);
        return mini;
    }

    // The mini window's size for the zoom, held there: vatSys's Resizeable only hides the size grip, and its border still
    // resizes the window, so the smallest and largest sizes are both this one
    void SizeMini(double zoom)
    {
        MinimumSize = Size.Empty;
        MaximumSize = Size.Empty;
        ClientSize = Scale(DefaultMiniSize, zoom);
        MinimumSize = Size;
        MaximumSize = Size;
    }

    // Moving, resizing, maximising or minimising the window takes it out of full screen
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LeaveFullscreenIfMoved();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        LeaveFullscreenIfMoved();
    }

    void LeaveFullscreenIfMoved()
    {
        if (!IsFullscreen || _settingFullscreenBounds)
        {
            return;
        }

        if (WindowState != FormWindowState.Normal || Bounds != Screen.FromControl(this).Bounds)
        {
            IsFullscreen = false;
            FullscreenChanged?.Invoke(false);
        }
    }

    void ApplyZoom()
    {
        if (!_browser.IsBrowserInitialized)
        {
            return;
        }

        // Chromium's zoom level is logarithmic: each step is 20% larger than the one before
        _browser.SetZoomLevel(Math.Log(_settings.Zoom) / Math.Log(1.2));
    }

    static double Clamp(double zoom)
    {
        if (double.IsNaN(zoom) || zoom <= 0)
        {
            return ExtensionSettings.DefaultZoom;
        }

        return Math.Round(Math.Min(MaxZoom, Math.Max(MinZoom, zoom)), 2);
    }

    static Size Scale(Size size, double factor)
    {
        return new Size((int)Math.Round(size.Width * factor), (int)Math.Round(size.Height * factor));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _browser.Dispose();
        }

        base.Dispose(disposing);
    }

    // Chromium's context menu (back, reload, print, view source...) never shows, even before the page has loaded and
    // cancels it itself
    sealed class NoContextMenuHandler : IContextMenuHandler
    {
        public void OnBeforeContextMenu(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame,
            IContextMenuParams parameters, IMenuModel model)
        {
            model.Clear();
        }

        public bool OnContextMenuCommand(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame,
            IContextMenuParams parameters, CefMenuCommand commandId, CefEventFlags eventFlags) => false;

        public void OnContextMenuDismissed(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame)
        {
        }

        public bool RunContextMenu(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame,
            IContextMenuParams parameters, IMenuModel model, IRunContextMenuCallback callback) => false;
    }

    /// <summary>
    /// F11 makes the window full screen, as in a browser. There are no zoom keys: the settings zoom the UI.
    /// CefSharp calls it on Chromium's UI thread, so it passes the change to the window's thread.
    /// </summary>
    sealed class FullscreenKeyboardHandler(VscsBrowserWindow window) : IKeyboardHandler
    {
        const int VkF11 = 0x7A;

        public bool OnPreKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode,
            int nativeKeyCode, CefEventFlags modifiers, bool isSystemKey, ref bool isKeyboardShortcut)
        {
            if (type != KeyType.RawKeyDown || window.IsDisposed)
            {
                return false;
            }

            if (windowsKeyCode != VkF11)
            {
                return false;
            }

            window.BeginInvoke(new MethodInvoker(() => window.SetFullscreen(!window.IsFullscreen)));
            return true;
        }

        public bool OnKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode,
            int nativeKeyCode, CefEventFlags modifiers, bool isSystemKey)
        {
            return false;
        }
    }
}
