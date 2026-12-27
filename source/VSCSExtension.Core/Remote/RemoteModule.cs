using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Remote;

public static class RemoteModule
{
    /// <summary>
    /// The UI protocol. Register the transport, and optionally an <see cref="IDesktopWindow"/>,
    /// <see cref="IRemoteAccess"/> and <see cref="Coordination.ILineColourProvider"/>.
    /// </summary>
    public static IServiceCollection AddRemoteHub(this IServiceCollection services) =>
        services
            .AddSingleton<UiPreferenceStore>()
            .AddSingleton<RemoteHub>();
}
