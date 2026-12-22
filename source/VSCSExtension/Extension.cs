using System.IO;
using System.Windows.Forms;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core;
using VSCSExtension.Core.Activity;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Radar;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core.Session;
using VSCSExtension.Hosting;
using VSCSExtension.Media;
using VSCSExtension.VatSys;
using VSCSExtension.VatSys.Attachments;
using VSCSExtension.VatSys.Input;
using VSCSExtension.Windows;
using vatsys;
using vatsys.Plugin;
using VatSysExtensions.Core;
using VatSysExtensions.Core.BackgroundWork;
using VatSysExtensions.Hosting;
using VatSysExtensions.MediatR;
using VatSysExtensions.Messaging;

namespace VSCSExtension;

/// <summary>
/// The vatSys extension. The vatSys Extension Host starts and stops it while vatSys runs.
/// </summary>
public class Extension : IExtension
{
#if DEBUG
    public const string Name = "VSCS Extension - Debug";
#else
    public const string Name = "VSCS Extension";
#endif

    /// <summary>
    /// The name that other plugins use to send messages to this extension.
    /// Should be the same as the ID in extension.json.
    /// </summary>
    public const string MailboxName = "dev.eoinmotherway.vscsextension";

    // The actions that undo things performed during startup, in the opposite sequence of the startup
    readonly Stack<Action> _stopActions = new();

    readonly BuiltInVscsWindow _builtInVscs = new();
    IErrorWindow _errorWindow = null!;
    WebServer _webServer = null!;
    ExtensionSettings _settings = null!;
    VscsWindowController _windowController = null!;
    IRadioProvider _radio = null!;
    IMessageBus _bus = null!;
    VscsBrowserWindow? _window;
    FrequencyChatWindow? _chatWindow;
    ToolStripMenuItem? _extensionMenuItem;
    ToolStripMenuItem? _builtInMenuItem;

    // The controller showed vatSys's VSCS from the menu: leave it showing
    bool _showBuiltInVscs;
    bool _stopped;

    // The service collection already contains the logging services and ExtensionContext
    public void ConfigureExtension(IServiceCollection services, ExtensionContext context)
    {
        services
            // Write logs to a file in the vatSys Files folder, with a new file each day
            .AddLogging(logging => logging.AddFile(Path.Combine(Helpers.GetFilesFolder(), "VSCSExtension-{Date}.log")))
            .AddErrorWindow(Name)
            .AddWorkQueue()
            .AddPluginMessenger(MailboxName)
            .AddMediatR(c => c.RegisterServicesFromAssemblyContaining<Extension>())
            .AddSingleton(_ => ExtensionSettings.Load())
            // The time, and how the services tell each other what happened
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IMessageBus, MessageBus>();

        // Coordination: every ICoordinationProvider registered here shows its lines on the VSCS.
        // To add another calling system (for example, our own WebRTC calls), register it as another ICoordinationProvider.
        services
            .AddSingleton<VatSysCoordinationProvider>()
            .AddSingleton<ICoordinationProvider>(sp => sp.GetRequiredService<VatSysCoordinationProvider>())
            .AddSingleton<CoordinationService>()
            .AddSingleton<CallHistory>();

        services
            .AddSingleton<VatSysRadioProvider>()
            .AddSingleton<IRadioProvider>(sp => sp.GetRequiredService<VatSysRadioProvider>())
            .AddSingleton<VatSysSessionProvider>()
            .AddSingleton<ISessionProvider>(sp => sp.GetRequiredService<VatSysSessionProvider>())
            .AddSingleton<PushToTalk>()
            .AddSingleton<VatSysSelectedPilotProvider>()
            .AddSingleton<ISelectedPilotProvider>(sp => sp.GetRequiredService<VatSysSelectedPilotProvider>())
            .AddSingleton<ILineColourProvider, VatSysLineColourProvider>()
            .AddSingleton<VscsWindowController>()
            .AddSingleton<IDesktopWindow>(sp => sp.GetRequiredService<VscsWindowController>())
            // RemoteAccess and WebServer need each other, so RemoteAccess gets the web server when it is first used
            .AddSingleton<IRemoteAccess>(sp => new RemoteAccess(
                sp.GetRequiredService<ExtensionSettings>(),
                sp.GetRequiredService<WebServer>))
            .AddSingleton<VatSysAudioSettings>()
            .AddSingleton<IAudioSettings>(sp => sp.GetRequiredService<VatSysAudioSettings>())
            .AddSingleton<InputLevelMeter>()
            .AddSingleton<RemoteHub>()
            .AddSingleton<WebServer>()

            // Recording and replay (the SAY AGAIN and PLAY BACK keys), AFK, the alerts, and the media effects. Each saves
            // its own section of the settings. AudioAttachments attaches them to vatSys's audio.
            .AddSingleton<SettingsProvider>()
            .AddSingleton<ISettingsProvider<PlaybackSettings>>(sp => sp.GetRequiredService<SettingsProvider>())
            .AddSingleton<ISettingsProvider<AlertSettings>>(sp => sp.GetRequiredService<SettingsProvider>())
            .AddSingleton<ISettingsProvider<EffectsSettings>>(sp => sp.GetRequiredService<SettingsProvider>())
            .AddSingleton<IAlertOutput, VatSysAlertOutput>()
            .AddSingleton<IRequestBreak, VatSysRequestBreak>()
            .AddSingleton<AfkService>()
            .AddSingleton<CapturePipeline>()
            .AddSingleton<ICaptureWriter>(sp => sp.GetRequiredService<CapturePipeline>())
            .AddSingleton<CaptureContextFeed>()
            .AddSingleton<PlaybackService>()
            .AddSingleton<AlertService>()
            .AddSingleton<AudioActivityTracker>()
            .AddSingleton<AudioEffects>()
            .AddSingleton<IEffectsState>(sp => sp.GetRequiredService<AudioEffects>())
            .AddSingleton<SayAgainPluginGuard>()
            .AddSingleton<AudioAttachments>()
            .AddSingleton<WindowsMediaEffects>()
            .AddSingleton<ReplayKeybinds>();
    }

    public Task StartAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        // The extension host calls StartAsync and StopAsync on vatSys's UI thread
        VatSysThread.Initialize();
        _errorWindow = serviceProvider.GetRequiredService<IErrorWindow>();
        var logger = serviceProvider.GetRequiredService<ILogger<Extension>>();
        var settings = serviceProvider.GetRequiredService<ExtensionSettings>();
        _settings = settings;
        _windowController = serviceProvider.GetRequiredService<VscsWindowController>();
        _radio = serviceProvider.GetRequiredService<IRadioProvider>();
        _bus = serviceProvider.GetRequiredService<IMessageBus>();

        // Connect the MediatR handlers that have [PluginMessageHandler] to the messages from other plugins.
        // Make sure you add all the handlers here before you start the messenger.
        var messenger = serviceProvider.GetRequiredService<IPluginMessenger>();
        var handlers = messenger.SubscribeHandlers(
            typeof(Extension).Assembly,
            serviceProvider.GetRequiredService<IMediator>(),
            new JsonMessageSerializer());
        _stopActions.Push(handlers.Dispose);
        messenger.Start();

        // Before anything starts, so they hear every start, end and change
        serviceProvider.GetRequiredService<AudioActivityTracker>();
        serviceProvider.GetRequiredService<AudioEffects>();
        serviceProvider.GetRequiredService<PlaybackService>();
        serviceProvider.GetRequiredService<CapturePipeline>();
        serviceProvider.GetRequiredService<CaptureContextFeed>();
        serviceProvider.GetRequiredService<CoordinationService>();
        serviceProvider.GetRequiredService<CallHistory>();
        serviceProvider.GetRequiredService<AlertService>();

        // Follow vatSys's frequencies, lines, connection, and audio settings.
        // The services started here undo it all when the extension host disposes them after StopAsync.
        serviceProvider.GetRequiredService<VatSysCoordinationProvider>().Start();
        serviceProvider.GetRequiredService<VatSysRadioProvider>().Start();
        serviceProvider.GetRequiredService<VatSysSessionProvider>().Start();
        serviceProvider.GetRequiredService<VatSysSelectedPilotProvider>().Start();
        serviceProvider.GetRequiredService<VatSysAudioSettings>().Start();

        // Before the web server, so that the first UI to connect gets their state
        serviceProvider.GetRequiredService<AfkService>().Start();
        serviceProvider.GetRequiredService<PlaybackService>().Start();
        serviceProvider.GetRequiredService<AlertService>().Start();
        StartAudio(serviceProvider);

        _webServer = serviceProvider.GetRequiredService<WebServer>();
        var warning = _webServer.Start();
        if (warning is not null)
        {
            _errorWindow.Show(warning);
        }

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

        logger.LogInformation("{Name} started at {Url}", Name, _webServer.LocalUrl);
        return Task.CompletedTask;
    }

    // vatSys's audio (recording and replay), the media effects, the handoff alerts and the replay keybinds: none of them
    // if the Say Again plugin is running, as it has them all too, and none if vatSys's audio can't be reached
    void StartAudio(IServiceProvider serviceProvider)
    {
        if (!serviceProvider.GetRequiredService<SayAgainPluginGuard>().Claim()) return;
        if (!serviceProvider.GetRequiredService<AudioAttachments>().Start()) return;

        serviceProvider.GetRequiredService<WindowsMediaEffects>().Start();
        try
        {
            var handoff = new HandoffMonitor(serviceProvider.GetRequiredService<IMessageBus>(), serviceProvider.GetRequiredService<TimeProvider>(),
                serviceProvider.GetRequiredService<ILoggerFactory>().CreateLogger<HandoffMonitor>(), _errorWindow);
            handoff.Start();
            _stopActions.Push(handoff.Dispose);
        }
        catch (Exception ex)
        {
            _errorWindow.ShowError(serviceProvider.GetRequiredService<ILogger<Extension>>(),
                "Handoff alerts are unavailable. Everything else still works.", ex);
        }

        serviceProvider.GetRequiredService<ReplayKeybinds>().Start();
    }

    // Undo all that StartAsync did.
    // After the extension is stopped, the extension host will dispose all services registered in IServiceProvider for
    // you, so the providers unsubscribe from vatSys, the web server stops, etc.
    public Task StopAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        _stopped = true;
        while (_stopActions.Count > 0)
        {
            _stopActions.Pop()();
        }

        return Task.CompletedTask;
    }

    // Two toggles in vatSys's Windows menu: our VSCS (with its frequency chat), and vatSys's own, which is only hidden,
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
                _errorWindow.Show($"Cannot hide the VSCS: {ex.Message}");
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
            _errorWindow.Show($"Cannot show or hide vatSys's VSCS: {ex.Message}");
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
            _errorWindow.Show($"Cannot open the VSCS: {ex.Message}");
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
        _window = new VscsBrowserWindow(_webServer.LocalUrl + "?desktop", _settings);
        _window.FormClosed += (_, _) =>
        {
            _window = null;
            _windowController.Window = null;
            _builtInVscs.Restore();
            UpdateMenuItems();
        };
        _window.VisibleChanged += OnWindowVisibleChanged;
        _windowController.Window = _window;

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

    // The frequency chat, which vatSys's VSCS window had, opens with ours: below it, the first time. Like the VSCS, it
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

        _chatWindow = new FrequencyChatWindow(_radio, _bus);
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
        _windowController.Window = null;
        _builtInVscs.Restore();
    }
}
