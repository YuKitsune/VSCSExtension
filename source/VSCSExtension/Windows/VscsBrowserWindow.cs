using System.Drawing;
using System.Windows.Forms;
using CefSharp;
using CefSharp.WinForms;
using Microsoft.Extensions.Logging;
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

    // Mini mode's size at zoom 1, as the UI lays it out (MiniPage.tsx): one key (5.5rem) and the maximise key (4rem), 6px
    // apart and inside 6px of padding
    static readonly Size MiniClientSize = new(6 + 88 + 6 + 64 + 6, 6 + 88 + 6);
    static readonly Size NormalMinimumSize = new(320, 240);

    // The settings' zoom keys change the zoom by this much, as in the vacs client
    const double ZoomStep = 0.05;
    const double MinZoom = 0.25;
    const double MaxZoom = 2.0;

    // On the first vatSys start after a new build was installed, the window has stayed white: no page, no connection to
    // the extension, and nothing in Chromium's log. Nobody has caught why yet. So the window does not trust a load to
    // work: it checks every few seconds that the page is showing, loads the page again if it has not shown for a while,
    // and starts a new browser if Chromium never made the first one.
    const int PageCheckIntervalMs = 2000;
    static readonly TimeSpan PageShowTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan BrowserStartTimeout = TimeSpan.FromSeconds(15);
    static readonly TimeSpan PageCheckScriptTimeout = TimeSpan.FromSeconds(3);

    // The UI draws into #root as soon as its script runs, before it has connected (main.tsx)
    const string PageShownScript =
        "(function () { var root = document.getElementById('root'); return !!root && root.childElementCount > 0; })()";

    readonly string _url;
    readonly ILogger _logger;
    readonly System.Windows.Forms.Timer _pageCheckTimer;

    // Since the current browser was made, or since the page last loaded or stopped showing
    readonly System.Diagnostics.Stopwatch _sincePageLoad = new();
    ChromiumWebBrowser _browser;
    bool _browserStarted;
    bool _pageShown;
    bool _checkingPage;
    readonly ExtensionSettings _settings;
    bool _closeAllowed;
    Rectangle _boundsBeforeFullscreen;
    bool _settingFullscreenBounds;
    Rectangle _boundsBeforeMini;
    double _zoomBeforeMini;

    public VscsBrowserWindow(string url, ExtensionSettings settings, ILogger logger)
    {
        _url = url;
        _logger = logger;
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

        _browser = CreateBrowser();
        Controls.Add(_browser);

        _pageCheckTimer = new System.Windows.Forms.Timer { Interval = PageCheckIntervalMs };
        _pageCheckTimer.Tick += PageCheckTimer_Tick;
        _pageCheckTimer.Start();
    }

    ChromiumWebBrowser CreateBrowser()
    {
        var browser = new ChromiumWebBrowser(_url)
        {
            Dock = DockStyle.Fill,
            KeyboardHandler = new FullscreenKeyboardHandler(this),
            MenuHandler = new NoContextMenuHandler(),
        };

        // Chromium keeps the zoom for the page's host, but only once the browser exists, and a reload can reset it
        browser.IsBrowserInitializedChanged += (_, _) => ApplyZoom();
        browser.FrameLoadEnd += (_, e) =>
        {
            if (e.Frame.IsMain)
            {
                ApplyZoom();
            }
        };

        // Raised on Chromium's thread. The page check loads the page again.
        browser.LoadError += (_, e) =>
        {
            if (e.Frame.IsMain && e.ErrorCode != CefErrorCode.Aborted)
            {
                _logger.LogWarning(
                    "VSCS window: cannot load {Url}: {Error} ({Code})", e.FailedUrl, e.ErrorText, e.ErrorCode);
            }
        };

        // Chromium makes its browser once the control has a window, so time the start from then
        browser.HandleCreated += (_, _) => _sincePageLoad.Restart();
        _browserStarted = false;
        _pageShown = false;
        return browser;
    }

    async void PageCheckTimer_Tick(object? sender, EventArgs e)
    {
        if (_checkingPage || IsDisposed || !_browser.IsHandleCreated)
        {
            return;
        }

        _checkingPage = true;
        try
        {
            await CheckPage();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "VSCS window: cannot check the page");
        }
        finally
        {
            _checkingPage = false;
        }
    }

    async Task CheckPage()
    {
        if (!_browser.IsBrowserInitialized)
        {
            if (_sincePageLoad.Elapsed >= BrowserStartTimeout)
            {
                _logger.LogWarning(
                    "VSCS window: Chromium did not start the browser within {Seconds} s, so starting a new one",
                    BrowserStartTimeout.TotalSeconds);
                ReplaceBrowser();
            }

            return;
        }

        if (!_browserStarted)
        {
            _browserStarted = true;
            _logger.LogInformation(
                "VSCS window: browser started after {Seconds:0.0} s, loading {Url}",
                _sincePageLoad.Elapsed.TotalSeconds,
                _url);
        }

        var browser = _browser;
        var shown = await IsPageShown(browser);
        if (IsDisposed || browser != _browser)
        {
            return;
        }

        if (shown)
        {
            if (!_pageShown)
            {
                _pageShown = true;
                _logger.LogInformation(
                    "VSCS window: the page is showing, {Seconds:0.0} s after it was loaded",
                    _sincePageLoad.Elapsed.TotalSeconds);
            }

            return;
        }

        if (_pageShown)
        {
            // It showed, and no longer does: the page is reloading, or Chromium's page process ended. Give it the
            // same time as a new load.
            _pageShown = false;
            _sincePageLoad.Restart();
            _logger.LogWarning("VSCS window: the page stopped showing");
            return;
        }

        if (_sincePageLoad.Elapsed >= PageShowTimeout)
        {
            _logger.LogWarning(
                "VSCS window: the page did not show within {Seconds} s, so loading it again",
                PageShowTimeout.TotalSeconds);
            _sincePageLoad.Restart();
            _browser.Load(_url);
        }
    }

    static async Task<bool> IsPageShown(ChromiumWebBrowser browser)
    {
        if (!browser.CanExecuteJavascriptInMainFrame)
        {
            return false;
        }

        try
        {
            var response = await browser.EvaluateScriptAsync(PageShownScript, PageCheckScriptTimeout, false);
            return response.Success && response.Result is true;
        }
        catch (Exception)
        {
            // The page did not answer in time, or has no script context yet. If that lasts, the page is loaded again,
            // and that is logged.
            return false;
        }
    }

    void ReplaceBrowser()
    {
        var old = _browser;
        _browser = CreateBrowser();
        Controls.Add(_browser);
        Controls.Remove(old);
        old.Dispose();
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
            ClientSize = Scale(MiniClientSize, newZoom);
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
    /// Shrinks the window to one key, where it is, or gives it back the size and place it had. Returns whether it is in
    /// mini mode. Use on the window's thread.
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
            _boundsBeforeMini = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _zoomBeforeMini = _settings.Zoom;
            WindowState = FormWindowState.Normal;
            MinimumSize = Size.Empty;
            Resizeable = false;
            ClientSize = Scale(MiniClientSize, _settings.Zoom);
        }
        else
        {
            MinimumSize = NormalMinimumSize;
            Resizeable = true;

            // Back where it was, at the size it had, grown or shrunk with any zoom since
            var factor = _settings.Zoom / _zoomBeforeMini;
            Bounds = new Rectangle(_boundsBeforeMini.Location, Scale(_boundsBeforeMini.Size, factor));
        }

        IsMini = mini;
        MiniChanged?.Invoke(mini);
        return mini;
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
            _pageCheckTimer.Dispose();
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
