using System.IO;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core;
using VSCSExtension.Core.Activity;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Atis;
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
using VatSysExtensions.Core;
using VatSysExtensions.Core.BackgroundWork;
using VatSysExtensions.Hosting;
using VatSysExtensions.MediatR;
using VatSysExtensions.Messaging;

namespace VSCSExtension;

/// <summary>
/// The vatSys extension: puts the modules together with vatSys, and starts and stops them. The vatSys Extension Host
/// starts and stops it while vatSys runs.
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
            .AddSingleton<IMessageBus, MessageBus>()
            // Each feature saves its own section of the settings
            .AddSingleton<SettingsProvider>()
            .AddSingleton<ISettingsProvider<PlaybackSettings>>(sp => sp.GetRequiredService<SettingsProvider>())
            .AddSingleton<ISettingsProvider<AlertSettings>>(sp => sp.GetRequiredService<SettingsProvider>())
            .AddSingleton<ISettingsProvider<EffectsSettings>>(sp => sp.GetRequiredService<SettingsProvider>())
            .AddSingleton<ISettingsProvider<UiPreferences>>(sp => sp.GetRequiredService<SettingsProvider>())
            .AddSingleton<ISettingsProvider<CoordinationSettings>>(sp => sp.GetRequiredService<SettingsProvider>());

        // The modules, created (so they hear everything) and started in this order, before the adapters start
        services
            .AddAudioActivity()
            .AddAudio()
            .AddCapture()
            .AddPlayback()
            .AddCoordination()
            .AddRadio()
            .AddAlerts()
            .AddAfk()
            .AddAtisMonitor()
            .AddRemoteHub();

        // vatSys: the adapters the modules use, which follow vatSys and publish what it does. Started in this order.
        // To add another calling system (for example, our own WebRTC calls), register it as another ICoordinationProvider.
        services
            .AddModule<VatSysCoordinationProvider>()
            .AddSingleton<ICoordinationProvider>(sp => sp.GetRequiredService<VatSysCoordinationProvider>())
            .AddModule<VatSysRadioProvider>()
            .AddSingleton<IRadioProvider>(sp => sp.GetRequiredService<VatSysRadioProvider>())
            .AddModule<VatSysSessionProvider>()
            .AddSingleton<ISessionProvider>(sp => sp.GetRequiredService<VatSysSessionProvider>())
            .AddModule<VatSysSelectedPilotProvider>()
            .AddSingleton<ISelectedPilotProvider>(sp => sp.GetRequiredService<VatSysSelectedPilotProvider>())
            .AddModule<VatSysAudioSettings>()
            .AddSingleton<IAudioSettings>(sp => sp.GetRequiredService<VatSysAudioSettings>())
            .AddModule<VatSysAtisProvider>()
            .AddSingleton<IAtisProvider>(sp => sp.GetRequiredService<VatSysAtisProvider>())
            .AddSingleton<IFrequencyText, VatSysFrequencyText>()
            .AddSingleton<ILineColourProvider, VatSysLineColourProvider>()
            .AddSingleton<IAlertOutput, VatSysAlertOutput>()
            .AddSingleton<IRequestBreak, VatSysRequestBreak>();

        // vatSys's audio: the attachments that record and replay, the media effects, the handoffs and the keybinds
        services
            .AddSingleton<SayAgainPluginGuard>()
            .AddSingleton<AudioAttachments>()
            .AddSingleton<WindowsMediaEffects>()
            .AddSingleton<ReplayKeybinds>()
            .AddModule<VatSysAudio>();

        // The UI: the web server, access from other devices, and the windows
        services
            .AddSingleton<WebListeners>()
            .AddSingleton<WebServer>()
            .AddSingleton<IRemoteAccess, RemoteAccess>()
            .AddSingleton<VscsWindowController>()
            .AddSingleton<IDesktopWindow>(sp => sp.GetRequiredService<VscsWindowController>())
            .AddSingleton<WindowManager>();
    }

    public Task StartAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        // The extension host calls StartAsync and StopAsync on vatSys's UI thread
        VatSysThread.Initialize();
        var logger = serviceProvider.GetRequiredService<ILogger<Extension>>();

        // Connect the MediatR handlers that have [PluginMessageHandler] to the messages from other plugins.
        // Make sure you add all the handlers here before you start the messenger.
        var messenger = serviceProvider.GetRequiredService<IPluginMessenger>();
        var handlers = messenger.SubscribeHandlers(
            typeof(Extension).Assembly,
            serviceProvider.GetRequiredService<IMediator>(),
            new JsonMessageSerializer());
        _stopActions.Push(handlers.Dispose);
        messenger.Start();

        // The modules and adapters. The extension host disposes them after StopAsync, which undoes what they started.
        serviceProvider.StartModules();

        // After the modules, so that the first UI to connect gets their state
        var webServer = serviceProvider.GetRequiredService<WebServer>();
        if (webServer.Start() is { } warning)
        {
            serviceProvider.GetRequiredService<IErrorWindow>().Show(warning);
        }

        var windows = serviceProvider.GetRequiredService<WindowManager>();
        windows.Start(webServer.LocalUrl);
        _stopActions.Push(windows.Stop);

        logger.LogInformation("{Name} started at {Url}", Name, webServer.LocalUrl);
        return Task.CompletedTask;
    }

    // Undo all that StartAsync did.
    // After the extension is stopped, the extension host will dispose all services registered in IServiceProvider for
    // you, so the providers unsubscribe from vatSys, the web server stops, etc.
    public Task StopAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        while (_stopActions.Count > 0)
        {
            _stopActions.Pop()();
        }

        return Task.CompletedTask;
    }
}
