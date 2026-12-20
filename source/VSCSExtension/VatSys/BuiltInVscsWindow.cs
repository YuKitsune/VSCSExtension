using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// Controls vatSys's own VSCS window.
/// </summary>
/// <remarks>
/// vatSys keeps the window in the non-public static field MMI.VSCSWindow.
/// If a vatSys update changes that, the window is simply left alone. Use on vatSys's UI thread only.
/// </remarks>
sealed class BuiltInVscsWindow
{
    static readonly FieldInfo? VscsWindowField =
        typeof(MMI).GetField("VSCSWindow", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    Form? _hiddenWindow;
    bool _wasVisible;

    public bool IsHidden => _hiddenWindow is not null;

    /// <summary>
    /// Hides vatSys's VSCS window, and keeps it hidden if vatSys shows it again, until <see cref="Restore"/>.
    /// </summary>
    public void Hide()
    {
        if (_hiddenWindow is not null ||
            VscsWindowField?.GetValue(null) is not Form window ||
            window.IsDisposed)
            return;

        _hiddenWindow = window;
        _wasVisible = window.Visible;
        window.VisibleChanged += OnVisibleChanged;
        
        if (window.Visible)
        {
            window.Hide();
        }
    }

    /// <summary>
    /// Shows vatSys's VSCS window again if it was showing before <see cref="Hide"/>.
    /// </summary>
    public void Restore()
    {
        var window = _hiddenWindow;
        if (window is null)
            return;

        _hiddenWindow = null;
        window.VisibleChanged -= OnVisibleChanged;
        
        if (_wasVisible && !window.IsDisposed)
        {
            window.Show();
        }
    }

    void OnVisibleChanged(object? sender, EventArgs e)
    {
        if (sender is not Form { Visible: true } window || !ReferenceEquals(window, _hiddenWindow))
            return;
        
        window.BeginInvoke(new MethodInvoker(window.Hide));
    }
}
