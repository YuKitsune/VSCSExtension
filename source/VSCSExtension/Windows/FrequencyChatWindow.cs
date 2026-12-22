using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using vatsys;
using VSCSExtension.Core.Radio;
using ScrollBar = VATSYSControls.ScrollBar;

namespace VSCSExtension.Windows;

/// <summary>
/// The text chat on the frequencies, which vatSys's own VSCS window had (and which the extension hides). Laid out and
/// behaving as vatSys's private and controller chat windows: the history, always scrolled to the newest message, and a
/// field to send. Left of the field is the callsign of the selected aircraft, which a message is addressed to. The
/// title shows the frequencies the controller receives on.
/// </summary>
/// <remarks>
/// vatSys sends and receives the messages: the window sends as vatSys's VSCS did, on the frequencies transmitting.
/// The window cannot be closed, as the VSCS cannot. Use on vatSys's UI thread.
/// </remarks>
sealed class FrequencyChatWindow : BaseForm
{
    const string Title = "Frequency Chat";

    // vatSys's VSCS sent through this: the frequencies, to (empty), the message, wants a response, responding to, close
    // request, direct text. Direct text keeps vatSys from opening its current messages window for the controller's own
    // message. Not public, so it is looked up.
    static readonly MethodInfo? SendRadioMessageMethod = typeof(Network).GetMethod(
        "SendRadioMessage",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
        null,
        [typeof(IList<int>), typeof(string), typeof(string), typeof(bool), typeof(RadioMessage), typeof(bool), typeof(bool)],
        null);

    static readonly FieldInfo? NetworkInstanceField =
        typeof(Network).GetField("Instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    readonly IRadioProvider _radio;
    readonly InsetPanel _historyPanel;
    readonly ChatHistoryBox _history;
    readonly ScrollBar _scrollBar;
    readonly Label _callsign;
    readonly TextField _message;
    readonly GenericButton _send;
    bool _closeAllowed;

    // The track whose selection changed last: on the radar, or on the ground (ASMGCS)
    bool _groundSelectedLast;

    // The controller middle-clicked the callsign away, or vatSys disconnected: none until the selection changes
    bool _callsignDismissed;

    // The callsign shown, which messages are addressed to, or null
    string? _addressee;

    public FrequencyChatWindow(IRadioProvider radio)
    {
        _radio = radio;
        var font = MMI.eurofont_winsml;

        Text = Title;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(414, 137);
        MinimumSize = new Size(331, 125);
        BackColor = Colours.GetColour(Colours.Identities.WindowBackground);

        // It closes only when the extension stops or vatSys exits
        HasCloseButton = false;
        HasMinimizeButton = true;
        HasSendBackButton = true;
        MiddleClickClose = false;
        HideOnClose = false;
        Resizeable = true;

        _history = new ChatHistoryBox
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BorderStyle = BorderStyle.None,
            Font = font,
            ForeColor = Colours.GetColour(Colours.Identities.NonInteractiveText),
            BackColor = Colours.GetColour(Colours.Identities.WindowBackground),
            Location = new Point(2, 2),
            Size = new Size(384, 99),
            ReadOnly = true,
            TabStop = false,
        };

        _historyPanel = new InsetPanel
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            Location = new Point(1, 2),
            Size = new Size(389, 106),
        };
        _historyPanel.Controls.Add(_history);

        _scrollBar = new ScrollBar
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(391, 2),
            Size = new Size(20, 106),
            MinimumSize = new Size(0, 7),
            Orientation = ScrollOrientation.VerticalScroll,
            ActualHeight = 10,
            PreferredHeight = 10,
            Change = 1,
            BackColor = Colours.GetColour(Colours.Identities.WindowButtonSelected),
            ForeColor = Colours.GetColour(Colours.Identities.WindowBackground),
        };

        _callsign = new Label
        {
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            Font = font,
            ForeColor = Colours.GetColour(Colours.Identities.InteractiveText),
            Location = new Point(1, 110),
            Size = new Size(0, 25),
            TextAlign = ContentAlignment.MiddleLeft,
            Visible = false,
        };
        _callsign.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Middle)
            {
                _callsignDismissed = true;
                UpdateCallsign();
            }
        };

        _message = new TextField
        {
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = SystemColors.ControlDark,
            ForeColor = SystemColors.ControlDark,
            Location = new Point(1, 110),
            Size = new Size(316, 25),
            NumericCharOnly = false,
            OctalOnly = false,
            TabIndex = 0,
        };
        _message.OnReturn += (_, _) => Send();

        _send = new GenericButton
        {
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Font = font,
            Location = new Point(317, 110),
            Size = new Size(73, 25),
            Text = "Send",
            TabIndex = 1,
            UseVisualStyleBackColor = true,
        };
        _send.Click += (_, _) => Send();

        Controls.Add(_scrollBar);
        Controls.Add(_send);
        Controls.Add(_message);
        Controls.Add(_callsign);
        Controls.Add(_historyPanel);

        // As vatSys's chat windows: the scroll bar moves the history, and the history keeps to the newest message
        _scrollBar.Scroll += (_, _) => _history.SetScrollPosition(_scrollBar.PercentageValue);
        _scrollBar.Scrolling += (_, _) => _history.SetScrollPosition(_scrollBar.PercentageValue);
        _scrollBar.SizeChanged += (_, _) => ConfigureScrollBar();
        _history.TextChanged += (_, _) => ScrollToEnd();
        _history.Layout += (_, _) => ScrollToEnd();
        _history.MouseWheel += (_, e) => Wheel(e.Delta);
        _history.LostFocus += (_, _) => _history.DeselectAll();

        Activated += (_, _) =>
        {
            FlashTitleBar = false;
            _message.Focus();
        };
        Shown += (_, _) =>
        {
            ScrollToEnd();
            _message.Focus();
        };

        foreach (var message in GetMessages())
        {
            Append(message);
        }

        UpdateCallsign();
        UpdateCanSend();
        UpdateTitle();
        ConfigureScrollBar();

        _radio.StationsChanged += OnStationsChanged;
        Network.NewRadioMessage += OnNewRadioMessage;
        MMI.SelectedTrackChanged += OnSelectedTrackChanged;
        MMI.SelectedGroundTrackChanged += OnSelectedGroundTrackChanged;
        Network.Connected += OnConnectionChanged;
        Network.ValidATCChanged += OnValidAtcChanged;
        Network.Disconnected += OnConnectionChanged;
    }

    /// <summary>Closes the window. The only way to close it, other than vatSys exiting.</summary>
    public void CloseWindow()
    {
        _closeAllowed = true;
        Close();

        if (!IsDisposed)
        {
            Dispose();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);

        // As the VSCS window: refuse Alt+F4 and the like, and let any other close go ahead
        e.Cancel = !_closeAllowed && e.CloseReason == CloseReason.UserClosing;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Wheel(e.Delta);
        base.OnMouseWheel(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _radio.StationsChanged -= OnStationsChanged;
            Network.NewRadioMessage -= OnNewRadioMessage;
            MMI.SelectedTrackChanged -= OnSelectedTrackChanged;
            MMI.SelectedGroundTrackChanged -= OnSelectedGroundTrackChanged;
            Network.Connected -= OnConnectionChanged;
            Network.Disconnected -= OnConnectionChanged;
            Network.ValidATCChanged -= OnValidAtcChanged;
        }

        base.Dispose(disposing);
    }

    void Send()
    {
        try
        {
            var text = _message.Text.Trim();
            if (text.Length == 0 || !Network.ValidATC)
            {
                return;
            }

            // As vatSys's VSCS: on every frequency transmitting
            var frequencies = Audio.VSCSFrequencies.Where(f => f.Transmit).Select(f => f.GetFSDFrequency()).ToList();
            if (frequencies.Count == 0)
            {
                Errors.Add(new Exception("Cannot broadcast text. Not transmitting on any frequencies"), "VSCS");
                return;
            }

            if (SendRadioMessageMethod is null || NetworkInstanceField?.GetValue(null) is not Network network)
            {
                Errors.Add(new Exception("Cannot send text on the frequencies in this version of vatSys"), "VSCS");
                return;
            }

            var message = FrequencyText.AddressTo(text, _addressee);
            SendRadioMessageMethod.Invoke(network, [frequencies, "", message, false, null, false, true]);
            _message.Text = "";
        }
        catch (Exception ex)
        {
            Errors.Add(new Exception($"Cannot send text on the frequencies: {(ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message}"), "VSCS");
        }
    }

    static List<RadioMessage> GetMessages()
    {
        try
        {
            return Network.GetRadioMessages?.ToList() ?? [];
        }
        catch (Exception)
        {
            // Changed while copying: the window starts without the earlier messages
            return [];
        }
    }

    void OnNewRadioMessage(object? sender, RadioMessageEventArgs e)
    {
        RunOnWindowThread(() =>
        {
            var message = e.Changed;
            Append(message);
            if (!IsOwn(message))
            {
                // As vatSys's chat windows
                FlashTitleBar = !ContainsFocus;
            }
        });
    }

    void OnSelectedTrackChanged(object? sender, EventArgs e)
    {
        RunOnWindowThread(() =>
        {
            _groundSelectedLast = false;
            _callsignDismissed = false;
            UpdateCallsign();
        });
    }

    void OnSelectedGroundTrackChanged(object? sender, EventArgs e)
    {
        RunOnWindowThread(() =>
        {
            _groundSelectedLast = true;
            _callsignDismissed = false;
            UpdateCallsign();
        });
    }

    // A track still selected when vatSys connects or disconnects is not an aircraft to talk to
    void OnConnectionChanged(object? sender, EventArgs e)
    {
        RunOnWindowThread(() =>
        {
            _callsignDismissed = true;
            UpdateCallsign();
        });
    }

    void OnStationsChanged(object? sender, EventArgs e)
    {
        RunOnWindowThread(UpdateTitle);
    }

    // The frequencies with RX on, in the order of the VSCS: "Frequency Chat - 118.500 / 124.200". Not Guard or Unicom:
    // no text goes out on them (their alias is the controller's own frequency).
    void UpdateTitle()
    {
        var frequencies = _radio.GetStations()
            .Where(s => s.Receive && s.Special is null)
            .Select(s => (s.Frequency / 1_000_000.0).ToString("0.000", CultureInfo.InvariantCulture))
            .Distinct()
            .ToList();
        var title = frequencies.Count > 0 ? $"{Title} - {string.Join(" / ", frequencies)}" : Title;
        if (Text != title)
        {
            Text = title;
        }
    }

    void OnValidAtcChanged(object? sender, EventArgs e)
    {
        RunOnWindowThread(UpdateCanSend);
    }

    // As vatSys's VSCS: only a controller may send. Observers see the messages.
    void UpdateCanSend()
    {
        _message.Enabled = Network.ValidATC;
        _send.Enabled = Network.ValidATC;
    }

    void RunOnWindowThread(Action action)
    {
        void Run()
        {
            if (IsDisposed)
            {
                return;
            }

            try
            {
                action();
            }
            catch (Exception ex)
            {
                // An exception on the UI thread would stop vatSys
                Errors.Add(ex, "VSCS");
            }
        }

        if (InvokeRequired)
        {
            if (IsHandleCreated)
            {
                BeginInvoke((MethodInvoker)Run);
            }
        }
        else
        {
            Run();
        }
    }

    // The selected aircraft: the track selected last, or the other if that one is deselected. The callsign is as wide
    // as it needs, and the message field takes the rest; without one, the field takes it all.
    void UpdateCallsign()
    {
        var track = _groundSelectedLast
            ? MMI.SelectedGroundTrack ?? MMI.SelectedTrack
            : MMI.SelectedTrack ?? MMI.SelectedGroundTrack;
        var callsign = _callsignDismissed || !Network.IsConnected ? null : CallsignOf(track);

        _addressee = callsign;
        _callsign.Text = callsign ?? "";
        _callsign.Visible = callsign is not null;
        _callsign.Width = callsign is null ? 0 : TextRenderer.MeasureText(callsign, _callsign.Font).Width + 4;

        var right = _send.Left;
        var left = callsign is null ? 1 : _callsign.Right + 2;
        _message.SetBounds(left, _message.Top, Math.Max(20, right - left), _message.Height);
    }

    // From the flight data record (a ground track's too), or the pilot of a radar track without one
    static string? CallsignOf(Track? track)
    {
        if (track is null)
        {
            return null;
        }

        var callsign = track.GetFDR(includeASMGCS: true)?.Callsign;
        if (string.IsNullOrWhiteSpace(callsign))
        {
            callsign = track.GetPilot()?.Callsign;
        }

        return string.IsNullOrWhiteSpace(callsign) ? null : callsign!.Trim().ToUpperInvariant();
    }

    static bool IsOwn(RadioMessage message)
    {
        return message.Sent || string.Equals(message.Address, Network.Callsign, StringComparison.OrdinalIgnoreCase);
    }

    // As vatSys's chat windows: the controller's own messages in the window's text colour, others' highlighted
    void Append(RadioMessage? message)
    {
        if (message is null)
        {
            return;
        }

        if (_history.TextLength > 0)
        {
            _history.AppendText(Environment.NewLine);
        }

        var time = message.TimeStamp.ToString("HH:mm:ss");
        if (IsOwn(message))
        {
            _history.AppendText($"({time})>> {message.Message}");
            return;
        }

        var start = _history.TextLength;
        _history.AppendText($"{message.Address} ({time}): {message.Message}");
        _history.Select(start, _history.TextLength - start);
        _history.SelectionColor = Colours.GetColour(Colours.Identities.InteractiveText);
        _history.Select(_history.TextLength, 0);
    }

    void ConfigureScrollBar()
    {
        _scrollBar.PreferredHeight = _history.ContentsHeight;
        _scrollBar.ActualHeight = _history.ClientRectangle.Height;
        _scrollBar.Change = _history.Font.Height;
    }

    void ScrollToEnd()
    {
        ConfigureScrollBar();
        _scrollBar.Value = _scrollBar.Maximum;
        _history.SetScrollPosition(1f);
    }

    void Wheel(int delta)
    {
        if (delta > 0)
        {
            _scrollBar.Value -= _scrollBar.Change;
        }
        else if (delta < 0)
        {
            _scrollBar.Value += _scrollBar.Change;
        }
    }

    /// <summary>
    /// The history, as vatSys's chat box (which is not public): a rich text box without its own scroll bars, which
    /// the window's vatSys scroll bar moves.
    /// </summary>
    sealed class ChatHistoryBox : RichTextBox
    {
        const int WM_NCCALCSIZE = 0x83;
        const int GWL_STYLE = -16;
        const int WS_VSCROLL = 0x200000;
        const int WS_HSCROLL = 0x100000;
        const int EM_REQUESTRESIZE = 0x441;
        const int EM_SETSCROLLPOS = 0x4DE;

        public ChatHistoryBox()
        {
            ScrollBars = RichTextBoxScrollBars.None;
            ContentsResized += (_, e) => ContentsHeight = e.NewRectangle.Height;
        }

        /// <summary>The height of all the text.</summary>
        public int ContentsHeight { get; private set; }

        /// <summary>Scrolls to a fraction of the way down, from 0 (the top) to 1 (the end).</summary>
        public void SetScrollPosition(float fraction)
        {
            var range = ContentsHeight - ClientRectangle.Height;
            var y = fraction <= 0 ? 0 : fraction >= 1 ? range : (int)Math.Round(fraction * range);
            var point = new Point { X = 0, Y = Math.Max(0, y) };
            SendMessage(Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref point);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            SendMessage(Handle, EM_REQUESTRESIZE, IntPtr.Zero, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            // Windows gives a rich text box scroll bars when its text overflows: take them away again
            if (m.Msg == WM_NCCALCSIZE)
            {
                var style = GetWindowLong(Handle, GWL_STYLE);
                if ((style & WS_VSCROLL) != 0)
                {
                    SetWindowLong(Handle, GWL_STYLE, style & ~WS_VSCROLL);
                }

                if ((style & WS_HSCROLL) != 0)
                {
                    SetWindowLong(Handle, GWL_STYLE, style & ~WS_HSCROLL);
                }
            }

            base.WndProc(ref m);
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref Point lParam);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int index);

        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int index, int value);
    }
}
