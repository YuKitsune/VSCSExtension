using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.VatSys;

/// <summary>
/// The standalone Say Again plugin records and replays the same transmissions, and has the same alerts and effects, so
/// only one of them may run. <see cref="Claim"/> claims them, so that the plugin turns itself off if it loads later; or,
/// if the plugin is running, says so and publishes <see cref="CaptureUnavailable"/>.
/// </summary>
sealed class SayAgainPluginGuard(IMessageBus bus, ILogger<SayAgainPluginGuard> logger, IErrorWindow errorWindow) : IDisposable
{
    // The Say Again plugin claims this when it loads
    const string LoadedFromKey = "AFVReplay.LoadedFrom";

    string? _claimed;

    /// <summary>Returns false if the Say Again plugin is running, and nothing that it does too may start.</summary>
    public bool Claim()
    {
        var here = typeof(SayAgainPluginGuard).Assembly.Location;
        if (string.IsNullOrEmpty(here))
        {
            here = Extension.Name;
        }

        var first = AppDomain.CurrentDomain.GetData(LoadedFromKey) as string;
        var pluginLoaded = AppDomain.CurrentDomain.GetAssemblies()
            .Any(a => string.Equals(a.GetName().Name, "AFVReplay", StringComparison.OrdinalIgnoreCase));
        if (pluginLoaded || (first is not null && !string.Equals(first, here, StringComparison.OrdinalIgnoreCase)))
        {
            bus.Publish(new CaptureUnavailable("the Say Again plugin is installed"));
            errorWindow.ShowError(logger,
                "The Say Again plugin is installed as well as the VSCS Extension, which now includes everything it does. So " +
                "that nothing is recorded and replayed twice, the VSCS does not record, and has no handoff alerts " +
                "or media effects. Remove the Say Again plugin from your Plugins folder to use the VSCS's.");
            return false;
        }

        AppDomain.CurrentDomain.SetData(LoadedFromKey, here);
        _claimed = here;
        return true;
    }

    /// <summary>Gives the claim up, so that a reloaded build of the extension can claim it again.</summary>
    public void Dispose()
    {
        if (_claimed is null)
        {
            return;
        }

        if (AppDomain.CurrentDomain.GetData(LoadedFromKey) as string == _claimed)
        {
            AppDomain.CurrentDomain.SetData(LoadedFromKey, null);
        }

        _claimed = null;
    }
}
