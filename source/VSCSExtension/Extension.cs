using System.IO;
using System.Windows.Forms;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core;
using VSCSExtension.ViewModels;
using VSCSExtension.Windows;
using vatsys;
using vatsys.Plugin;
using VatSysExtensions.Core;
using VatSysExtensions.Core.BackgroundWork;
using VatSysExtensions.Hosting;
using VatSysExtensions.MediatR;
using VatSysExtensions.Messaging;
using VatSysExtensions.Windows;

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

    IErrorWindow _errorWindow = null!;
    WindowManager _windowManager = null!;
    IMediator _mediator = null!;

    // The service collection already contains the logging services and ExtensionContext
    public void ConfigureExtension(IServiceCollection services, ExtensionContext context)
    {
        services
            // Write logs to a file in the vatSys Files folder, with a new file each day
            .AddLogging(logging => logging.AddFile(Path.Combine(Helpers.GetFilesFolder(), "VSCSExtension-{Date}.log")))
            .AddErrorWindow(Name)
            .AddWindowManager()
            .AddWorkQueue()
            .AddPluginMessenger(MailboxName)
            .AddMediatR(c => c
                .RegisterServicesFromAssemblyContaining<Extension>()
                .RegisterServicesFromAssemblyContaining<Counter>())
            .AddSingleton<Counter>();
    }

    public Task StartAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        _errorWindow = serviceProvider.GetRequiredService<IErrorWindow>();
        _windowManager = serviceProvider.GetRequiredService<WindowManager>();
        _mediator = serviceProvider.GetRequiredService<IMediator>();

        AddMenuItem();

        // Connect the MediatR handlers that have [PluginMessageHandler] to the messages from other plugins.
        // Make sure you add all the handlers here before you start the messenger.
        var messenger = serviceProvider.GetRequiredService<IPluginMessenger>();
        var handlers = messenger.SubscribeHandlers(
            typeof(Extension).Assembly,
            _mediator,
            new JsonMessageSerializer());
        _stopActions.Push(handlers.Dispose);
        messenger.Start();

        _stopActions.Push(() => _windowManager.Close(WindowKeys.Counter));

        serviceProvider.GetRequiredService<ILogger<Extension>>().LogInformation("{Name} started", Name);
        return Task.CompletedTask;
    }

    // Undo all that StartAsync did.
    // After the extension is stopped, the extension host will dispose all services registered in IServiceProvider for
    // you, so the messenger closes its mailbox, the work queue stops, etc.
    // Anything you've configured yourself, or anything non-IDisposable that needs to be undone should be done here.
    public Task StopAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        while (_stopActions.Count > 0)
            _stopActions.Pop()();

        return Task.CompletedTask;
    }

    void AddMenuItem()
    {
        var item = new ToolStripMenuItem(Name);
        item.Click += (_, _) => ToggleCounterWindow();

        MMI.AddCustomMenuItem(new CustomToolStripMenuItem(
            CustomToolStripMenuItemWindowType.Main,
            CustomToolStripMenuItemCategory.Tools,
            item));

        _stopActions.Push(() => item.Owner?.Items.Remove(item));
    }

    // The menu item click occurs on the UI thread.
    // An exception that is not caught on the UI thread stops vatSys, so make sure you catch exceptions in any method
    // call from vatSys to your extension.
    void ToggleCounterWindow()
    {
        try
        {
            _windowManager.Toggle(
                WindowKeys.Counter,
                Name,
                _ => new CounterView(new CounterViewModel(_mediator, _errorWindow)),
                new WindowOptions { CanMinimise = false });
        }
        catch (Exception ex)
        {
            _errorWindow.Show($"Cannot open or close the window: {ex.Message}");
        }
    }
}
