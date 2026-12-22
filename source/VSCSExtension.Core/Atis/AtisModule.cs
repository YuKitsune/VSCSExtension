using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Atis;

public static class AtisModule
{
    /// <summary>
    /// The ATIS monitor: the voice ATISes on the air, and listening to any one of them. Register an
    /// <see cref="IAtisProvider"/> too.
    /// </summary>
    public static IServiceCollection AddAtisMonitor(this IServiceCollection services) =>
        services
            .AddModule<AtisMonitorService>();
}
