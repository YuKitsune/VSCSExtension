using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CefSharp;
using CefSharp.WinForms;
using VSCSExtension.Core.Remote;

namespace VSCSExtension.Windows;

/// <summary>
/// A floating window without a frame or title bar that shows the web UI, in the Chromium browser that vatSys ships
/// (CefSharp). vatSys starts CefSharp when it starts, so the window only has to create a browser.
/// </summary>
/// <remarks>
/// The UI's top bar moves the window (<see cref="BeginDrag"/>), and invisible strips along the UI's edges resize it
/// (<see cref="BeginResize"/>), so there is no border to see. Zooming resizes it too.
/// </remarks>
sealed class VscsBrowserWindow : Form
{
    const int WmNcLButtonDown = 0xA1;
    const int HtCaption = 2;
    const int HtLeft = 10, HtRight = 11, HtTop = 12, HtTopLeft = 13, HtTopRight = 14;
    const int HtBottom = 15, HtBottomLeft = 16, HtBottomRight = 17;

    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    // The size of the vacs client's window, which the UI is laid out for, at zoom 1
    static readonly Size BaseClientSize = new(1000, 753);

    // As in the vacs client: Ctrl + and Ctrl - change the zoom by this much
    const double ZoomStep = 0.05;
    const double MinZoom = 0.25;
    const double MaxZoom = 2.0;

    readonly ChromiumWebBrowser _browser;
    readonly ExtensionSettings _settings;
    bool _closeAllowed;
    Rectangle _boundsBeforeFullscreen;
    bool _settingFullscreenBounds;

    public VscsBrowserWindow(string url, ExtensionSettings settings)
    {
        _settings = settings;
        _settings.Zoom = Clamp(_settings.Zoom);

        Text = "VSCS";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = Scale(BaseClientSize, _settings.Zoom);
        MinimumSize = new Size(320, 240);

        _browser = new ChromiumWebBrowser(url)
        {
            Dock = DockStyle.Fill,
            KeyboardHandler = new ZoomKeyboardHandler(this),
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
    }

    /// <summary>
    /// Moves the window with the mouse, as dragging a title bar does, if the left button is still down. The UI calls it
    /// when the top bar is pressed. Use on the window's thread.
    /// </summary>
    public void BeginDrag()
    {
        BeginMouseLoop(HtCaption);
    }

    /// <summary>
    /// Resizes the window by the edge with the mouse, as dragging a frame does, if the left button is still down. The
    /// UI calls it when one of its invisible edges is pressed. Use on the window's thread.
    /// </summary>
    public void BeginResize(WindowEdge edge)
    {
        BeginMouseLoop(edge switch
        {
            WindowEdge.Left => HtLeft,
            WindowEdge.Right => HtRight,
            WindowEdge.Top => HtTop,
            WindowEdge.Bottom => HtBottom,
            WindowEdge.TopLeft => HtTopLeft,
            WindowEdge.TopRight => HtTopRight,
            WindowEdge.BottomLeft => HtBottomLeft,
            _ => HtBottomRight,
        });
    }

    // Starts Windows' own move or resize loop, as if the title bar or frame (hitTest) were pressed
    void BeginMouseLoop(int hitTest)
    {
        // The press reaches us after a moment. If the button is already up (a click), the loop would follow the mouse
        // until the next click.
        if (IsFullscreen || WindowState != FormWindowState.Normal || (MouseButtons & MouseButtons.Left) == 0)
        {
            return;
        }

        // The browser holds the mouse while the button is down. Hand it to Windows' loop, which runs until the button
        // is let go.
        ReleaseCapture();
        SendMessage(Handle, WmNcLButtonDown, (IntPtr)hitTest, IntPtr.Zero);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);

        // Alt+F4 and the like. Closing for any other reason (vatSys exiting, Windows shutting down) goes ahead.
        if (!_closeAllowed && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
        }
    }

    /// <summary>Raised on the window's thread when the window goes in or out of full screen.</summary>
    public event Action<bool>? FullscreenChanged;

    /// <summary>The window fills its screen.</summary>
    public bool IsFullscreen { get; private set; }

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
        if (WindowState == FormWindowState.Normal && !IsFullscreen)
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

    /// <summary>
    /// Ctrl +, Ctrl -, and Ctrl 0 (on the main keys or the number pad) zoom the UI, as in the vacs client. F11 makes
    /// the window full screen, as in a browser.
    /// CefSharp calls it on Chromium's UI thread, so it passes the change to the window's thread.
    /// </summary>
    sealed class ZoomKeyboardHandler(VscsBrowserWindow window) : IKeyboardHandler
    {
        const int VkOemPlus = 0xBB; // = and +
        const int VkOemMinus = 0xBD;
        const int VkAdd = 0x6B;
        const int VkSubtract = 0x6D;
        const int Vk0 = 0x30;
        const int VkNumpad0 = 0x60;
        const int VkF11 = 0x7A;

        public bool OnPreKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode,
            int nativeKeyCode, CefEventFlags modifiers, bool isSystemKey, ref bool isKeyboardShortcut)
        {
            if (type != KeyType.RawKeyDown || window.IsDisposed)
            {
                return false;
            }

            if (windowsKeyCode == VkF11)
            {
                window.BeginInvoke(new MethodInvoker(() => window.SetFullscreen(!window.IsFullscreen)));
                return true;
            }

            if ((modifiers & CefEventFlags.ControlDown) == 0)
            {
                return false;
            }

            ZoomChange? change = windowsKeyCode switch
            {
                VkOemPlus or VkAdd => ZoomChange.Increase,
                VkOemMinus or VkSubtract => ZoomChange.Decrease,
                Vk0 or VkNumpad0 => ZoomChange.Reset,
                _ => null,
            };

            if (change is null)
            {
                return false;
            }

            window.BeginInvoke(new MethodInvoker(() => window.ChangeZoom(change.Value)));
            return true;
        }

        public bool OnKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode,
            int nativeKeyCode, CefEventFlags modifiers, bool isSystemKey)
        {
            return false;
        }
    }
}
