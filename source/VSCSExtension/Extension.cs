using System.IO;
using System.Windows.Forms;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core.Session;
using VSCSExtension.Hosting;
using VSCSExtension.VatSys;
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
    VscsBrowserWindow? _window;
    FrequencyChatWindow? _chatWindow;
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
            .AddSingleton(_ => ExtensionSettings.Load());

        // Coordination: every ICoordinationProvider registered here shows its lines on the VSCS.
        // To add another calling system (for example, our own WebRTC calls), register it as another ICoordinationProvider.
        services
            .AddSingleton<VatSysCoordinationProvider>()
            .AddSingleton<ICoordinationProvider>(sp => sp.GetRequiredService<VatSysCoordinationProvider>())
            .AddSingleton<CoordinationService>();

        services
            .AddSingleton<VatSysRadioProvider>()
            .AddSingleton<IRadioProvider>(sp => sp.GetRequiredService<VatSysRadioProvider>())
            .AddSingleton<VatSysSessionProvider>()
            .AddSingleton<ISessionProvider>(sp => sp.GetRequiredService<VatSysSessionProvider>())
            .AddSingleton<ILineColourProvider, VatSysLineColourProvider>()
            .AddSingleton<VscsWindowController>()
            .AddSingleton<IDesktopWindow>(sp => sp.GetRequiredService<VscsWindowController>())
            // RemoteAccess and WebServer need each other, so RemoteAccess gets the web server when it is first used
            .AddSingleton<IRemoteAccess>(sp => new RemoteAccess(
                sp.GetRequiredService<ExtensionSettings>(),
                sp.GetRequiredService<WebServer>))
            .AddSingleton<RemoteHub>()
            .AddSingleton<WebServer>();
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

        // Connect the MediatR handlers that have [PluginMessageHandler] to the messages from other plugins.
        // Make sure you add all the handlers here before you start the messenger.
        var messenger = serviceProvider.GetRequiredService<IPluginMessenger>();
        var handlers = messenger.SubscribeHandlers(
            typeof(Extension).Assembly,
            serviceProvider.GetRequiredService<IMediator>(),
            new JsonMessageSerializer());
        _stopActions.Push(handlers.Dispose);
        messenger.Start();

        // Follow vatSys's frequencies, lines, and connection. The providers unsubscribe from vatSys's static events
        // in StopAsync, so that an old build does not keep running after a reload.
        var coordination = serviceProvider.GetRequiredService<VatSysCoordinationProvider>();
        coordination.Start();
        _stopActions.Push(coordination.Stop);
        
        var radio = serviceProvider.GetRequiredService<VatSysRadioProvider>();
        radio.Start();
        _stopActions.Push(radio.Stop);
        
        var session = serviceProvider.GetRequiredService<VatSysSessionProvider>();
        session.Start();
        _stopActions.Push(session.Stop);

        _webServer = serviceProvider.GetRequiredService<WebServer>();
        var warning = _webServer.Start();
        // Free the port now, so that a reloaded build can listen on it
        _stopActions.Push(_webServer.Dispose);
        if (warning is not null)
        {
            _errorWindow.Show(warning);
        }

        AddMenuItem();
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

    void AddMenuItem()
    {
        var item = new ToolStripMenuItem("VSCS (web)");
        // The VSCS cannot be closed, so the menu item only opens it, or brings it to the front
        item.Click += (_, _) => OpenWindow();

        MMI.AddCustomMenuItem(new CustomToolStripMenuItem(
            CustomToolStripMenuItemWindowType.Main,
            CustomToolStripMenuItemCategory.Windows,
            item));

        _stopActions.Push(() => item.Owner?.Items.Remove(item));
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
        if (_window is { IsDisposed: false })
        {
            if (_window.WindowState == FormWindowState.Minimized)
            {
                _window.WindowState = FormWindowState.Normal;
            }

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
        };
        _windowController.Window = _window;

        // vatSys may create its VSCS window after the extension starts (for example, when a profile loads), so try
        // again whenever ours comes to the front. Hide does nothing once the window is hidden.
        _window.Activated += (_, _) => _builtInVscs.Hide();

        _builtInVscs.Hide();

        // Owned by vatSys's main window, like vatSys's own windows. A window without an owner goes behind the main
        // window (which usually fills the screen) whenever the main window is activated.
        var owner = VatSysMainForm.Get();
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
            if (_chatWindow.WindowState == FormWindowState.Minimized)
            {
                _chatWindow.WindowState = FormWindowState.Normal;
            }

            return;
        }

        _chatWindow = new FrequencyChatWindow();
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
