using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// Shows and hides vatSys's own VSCS window.
/// </summary>
/// <remarks>
/// vatSys keeps the window in the non-public static field MMI.VSCSWindow, and has no menu item for it. If a vatSys
/// update changes that, the window is simply left alone. Use on vatSys's UI thread only.
/// </remarks>
sealed class BuiltInVscsWindow
{
    static readonly FieldInfo? VscsWindowField =
        typeof(MMI).GetField("VSCSWindow", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    Form? _window;
    bool _keepHidden;
    bool? _visibleBeforeHiding;

    /// <summary>Raised when the window shows or hides, whoever shows or hides it.</summary>
    public event EventHandler? VisibleChanged;

    /// <summary>The window is showing.</summary>
    public bool Visible => GetWindow()?.Visible == true;

    /// <summary>
    /// Hides vatSys's VSCS window, and keeps it hidden if vatSys shows it again, until <see cref="Show"/> or
    /// <see cref="Restore"/>.
    /// </summary>
    public void Hide()
    {
        var window = GetWindow();
        if (window is null)
        {
            return;
        }

        _visibleBeforeHiding ??= window.Visible;
        _keepHidden = true;
        if (window.Visible)
        {
            window.Hide();
        }
    }

    /// <summary>Shows vatSys's VSCS window, and stops keeping it hidden.</summary>
    public void Show()
    {
        _keepHidden = false;
        var window = GetWindow();
        if (window is null)
        {
            return;
        }

        if (!window.Visible)
        {
            // Owned by vatSys's main window, like vatSys's other windows, so it stays in front of it
            if (window.Owner is null && VatSysMainForm.Get() is { } owner)
            {
                window.Owner = owner;
            }

            window.Show();
        }

        MMI.EnsureWindowVisible(window);
        window.Activate();
    }

    /// <summary>
    /// When the extension stops: shows vatSys's VSCS window again if it was showing before it was first hidden, and lets
    /// it be.
    /// </summary>
    public void Restore()
    {
        var window = GetWindow();
        _keepHidden = false;
        if (window is not null)
        {
            window.VisibleChanged -= OnVisibleChanged;
            if (_visibleBeforeHiding == true && !window.Visible)
            {
                window.Show();
            }
        }

        _window = null;
        _visibleBeforeHiding = null;
    }

    // The window, followed so that the menu knows when it shows or hides
    Form? GetWindow()
    {
        if (VscsWindowField?.GetValue(null) is not Form { IsDisposed: false } window)
        {
            return null;
        }

        if (!ReferenceEquals(window, _window))
        {
            if (_window is not null)
            {
                _window.VisibleChanged -= OnVisibleChanged;
            }

            _window = window;
            window.VisibleChanged += OnVisibleChanged;
        }

        return window;
    }

    void OnVisibleChanged(object? sender, EventArgs e)
    {
        if (sender is Form { Visible: true } window && _keepHidden && ReferenceEquals(window, _window))
        {
            window.BeginInvoke(new MethodInvoker(window.Hide));
        }

        VisibleChanged?.Invoke(this, EventArgs.Empty);
    }
}
