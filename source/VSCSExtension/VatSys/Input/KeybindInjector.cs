using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System;
using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.VatSys.Input;

/// <summary>
/// Adds "Replay Last" and "Replay Coord" rows to vatSys's Keyboard Settings window, under Quick Text in the Comms column.
/// It looks and behaves like the PTT buttons: left click to capture (keyboard, mouse or joystick),
/// right click to capture without joysticks, middle click to clear. Disposing takes the rows out again, so that a
/// reloaded build of the extension adds its own.
/// </summary>
sealed class KeybindInjector : IDisposable
{
    const string WindowTypeName = "vatsys.KeyboardSettingsWindow";

    /// <summary>One key row: its label, the poller that listens for it, and where it's saved.</summary>
    internal sealed class Binding
    {
        public Binding(string label, string buttonName, InputPoller poller, Func<string> get, Action<string> set)
        {
            Label = label; ButtonName = buttonName; Poller = poller; Get = get; Set = set;
        }
        public string Label { get; }
        public string ButtonName { get; }
        public InputPoller Poller { get; }
        public Func<string> Get { get; }
        public Action<string> Set { get; }
    }

    readonly Binding[] bindings;
    readonly List<Injected> injected = new();
    readonly Action saveSettings;
    readonly ILogger logger;
    readonly IErrorWindow errorWindow;
    System.Windows.Forms.Timer? timer;
    CancellationTokenSource? capture;
    bool includeJoysticks = true;
    bool failedOnce;

    public KeybindInjector(Action saveSettings, ILogger logger, IErrorWindow errorWindow, params Binding[] bindings)
    {
        this.saveSettings = saveSettings;
        this.logger = logger;
        this.errorWindow = errorWindow;
        this.bindings = bindings;
    }

    /// <summary>Call on the UI thread.</summary>
    public void Start()
    {
        timer = new System.Windows.Forms.Timer { Interval = 300 };
        timer.Tick += (s, e) => Scan();
        timer.Start();
    }

    void Scan()
    {
        foreach (Form form in Application.OpenForms)
        {
            if (form.GetType().FullName != WindowTypeName || form.IsDisposed)
            {
                continue;
            }

            if (form.Controls.Find(bindings[0].ButtonName, true).Length > 0)
            {
                continue;
            }

            injected.RemoveAll(i => i.Table.IsDisposed);
            try
            {
                Inject(form);
            }
            catch (Exception ex)
            {
                if (!failedOnce)
                {
                    failedOnce = true;
                    errorWindow.ShowError(logger, "Could not add the Replay keys to the Keyboard window.", ex);
                }
            }
        }
    }

    void Inject(Form form)
    {
        var table = GetField<TableLayoutPanel>(form, "tableLayoutPanel1");
        var templateButton = GetField<CheckBox>(form, "textToggleButton");
        var templateLabel = GetField<Label>(form, "textLabel28");
        if (table == null || templateButton == null || templateLabel == null)
        {
            throw new InvalidOperationException("Keyboard window layout not recognised");
        }

        int templateRow = table.GetRow(templateButton);
        var style = templateRow >= 0 && templateRow < table.RowStyles.Count ? table.RowStyles[templateRow] : null;
        var added = new Injected(table, table.RowCount, table.RowStyles.Count);
        injected.Add(added);
        table.SuspendLayout();
        foreach (var binding in bindings)
        {
            var label = (Label)Activator.CreateInstance(templateLabel.GetType(), true);
            CopyProperties(templateLabel, label, "Anchor", "AutoSize", "Font", "ForeColor", "BackColor", "Margin", "TextAlign", "HasBorder", "InteractiveText");
            label.Text = binding.Label;

            var button = (CheckBox)Activator.CreateInstance(templateButton.GetType(), true);
            CopyProperties(templateButton, button, "Appearance", "FlatStyle", "Font", "Size", "BackColor", "ForeColor", "TextAlign", "Margin", "Anchor", "SubFont", "UseVisualStyleBackColor");
            button.AutoCheck = false;
            button.Name = binding.ButtonName;
            button.Tag = binding;
            button.BackColor = vatsys.Colours.GetColour(vatsys.Colours.Identities.VSCSBackground);
            button.Text = InputBinding.Describe(binding.Get());
            button.MouseUp += Button_MouseUp;
            button.CheckedChanged += Button_CheckedChanged;
            button.LostFocus += (s, e) => { if (button.Checked) { button.Checked = false; } };

            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(style != null ? new RowStyle(style.SizeType, style.Height) : new RowStyle());
            table.Controls.Add(label, 0, row);
            table.Controls.Add(button, 1, row);
            added.Controls.Add(label);
            added.Controls.Add(button);
        }
        table.ResumeLayout(true);

        // The table grows itself; make sure the window is tall enough to show the new row.
        var parent = table.Parent;
        if (parent != null)
        {
            int overflow = table.Bottom + table.Margin.Bottom - parent.ClientSize.Height;
            if (overflow > 0)
            {
                form.Height += overflow;
            }
        }
    }

    void Button_MouseUp(object sender, MouseEventArgs e)
    {
        var button = (CheckBox)sender;
        switch (e.Button)
        {
            case MouseButtons.Middle:
                if (button.Checked)
                {
                    button.Checked = false;
                }

                SetBinding((Binding)button.Tag, "");
                button.Text = "";
                break;
            case MouseButtons.Left:
                includeJoysticks = true;
                button.Checked = !button.Checked;
                break;
            case MouseButtons.Right:
                includeJoysticks = false;
                button.Checked = !button.Checked;
                break;
        }
    }

    async void Button_CheckedChanged(object sender, EventArgs e)
    {
        var button = (CheckBox)sender;
        if (!button.Checked)
        {
            Cursor.Clip = Rectangle.Empty;
            capture?.Cancel();
            return;
        }
        if (capture != null)
        {
            return; // already capturing
        }

        var binding = (Binding)button.Tag;
        Cursor.Clip = button.RectangleToScreen(button.ClientRectangle);
        capture = new CancellationTokenSource();
        foreach (var b in bindings)
        {
            b.Poller.Paused = true;
        }

        string? json = null;
        try
        {
            // vatSys's input loop has to be stopped while capturing; PTT is briefly unavailable,
            // exactly as when setting a PTT key.
            VatSysBridge.StopVatSysInput();
            json = await VatSysBridge.MapInputAsync(includeJoysticks, capture.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            errorWindow.ShowError(logger, "Could not capture the Replay key.", ex);
        }
        finally
        {
            try { VatSysBridge.StartVatSysInput(); }
            catch (Exception ex) { errorWindow.ShowError(logger, "vatSys input could not be restarted. Reopen the Keyboard window and set any key to restore PTT.", ex); }
            foreach (var b in bindings)
            {
                b.Poller.Paused = false;
            }

            capture.Dispose();
            capture = null;
        }

        void Finish()
        {
            if (json != null && !InputBinding.Describe(json).Equals(""))
            {
                SetBinding(binding, json);
            }

            button.Text = InputBinding.Describe(binding.Get());
            Cursor.Clip = Rectangle.Empty;
            if (button.Checked)
            {
                button.Checked = false;
            }
        }
        if (button.IsDisposed)
        {
            return;
        }

        if (button.InvokeRequired)
        {
            button.BeginInvoke((MethodInvoker)Finish);
        }
        else
        {
            Finish();
        }
    }

    void SetBinding(Binding binding, string json)
    {
        binding.Set(json ?? "");
        binding.Poller.SetBinding(binding.Get());
        saveSettings();
    }

    static T? GetField<T>(object owner, string name) where T : class =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(owner) as T;

    static void CopyProperties(object from, object to, params string[] names)
    {
        foreach (var name in names)
        {
            try
            {
                var p = from.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null && p.CanRead && p.CanWrite)
                {
                    p.SetValue(to, p.GetValue(from));
                }
            }
            catch { }
        }
    }

    /// <summary>Takes the rows out of every Keyboard window still open. Call on the UI thread.</summary>
    void RemoveRows()
    {
        foreach (var rows in injected)
        {
            var table = rows.Table;
            if (table.IsDisposed)
            {
                continue;
            }

            try
            {
                table.SuspendLayout();
                foreach (var control in rows.Controls)
                {
                    table.Controls.Remove(control);
                    control.Dispose();
                }

                while (table.RowStyles.Count > rows.RowStyleCount)
                {
                    table.RowStyles.RemoveAt(table.RowStyles.Count - 1);
                }

                table.RowCount = rows.RowCount;
                table.ResumeLayout(true);
            }
            catch (Exception ex)
            {
                logger.LogWarning("keyboard window rows not removed: {Error}", ex.GetType().Name);
            }
        }

        injected.Clear();
    }

    public void Dispose()
    {
        timer?.Dispose();
        capture?.Cancel();
        Cursor.Clip = Rectangle.Empty;
        RemoveRows();
    }

    /// <summary>The rows added to one Keyboard window, and its table as it was before.</summary>
    sealed class Injected(TableLayoutPanel table, int rowCount, int rowStyleCount)
    {
        public TableLayoutPanel Table { get; } = table;
        public int RowCount { get; } = rowCount;
        public int RowStyleCount { get; } = rowStyleCount;
        public List<Control> Controls { get; } = new();
    }
}
