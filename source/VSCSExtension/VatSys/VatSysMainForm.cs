using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's main window. vatSys's own windows are owned by it, so they stay in front of it and minimise with it.
/// </summary>
/// <remarks>
/// vatSys keeps it in the non-public static field MMI.MainForm. Use on vatSys's UI thread only.
/// </remarks>
static class VatSysMainForm
{
    static readonly FieldInfo? MainFormField =
        typeof(MMI).GetField("MainForm", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    /// <summary>The main window, or null if vatSys has not made it (or a vatSys update moved it).</summary>
    public static Form? Get()
    {
        return MainFormField?.GetValue(null) as Form is { IsDisposed: false } form ? form : null;
    }

    /// <summary>
    /// Runs the action once the main window is showing: at once if it is, otherwise when it first appears.
    /// A window that vatSys's main window owns would be hidden with it while vatSys starts.
    /// </summary>
    public static void WhenShown(Action action)
    {
        var form = Get();
        if (form is null || form.Visible)
        {
            action();
            return;
        }

        void OnVisibleChanged(object? sender, EventArgs e)
        {
            if (!form.Visible)
            {
                return;
            }

            form.VisibleChanged -= OnVisibleChanged;
            action();
        }

        form.VisibleChanged += OnVisibleChanged;
    }
}
