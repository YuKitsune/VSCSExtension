using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Atis;

public static class AtisModule
{
    /// <summary>
    /// The ATIS monitor: a button for each voice ATIS on the air, which listens to it. Register an
    /// <see cref="IAtisProvider"/> too.
    /// </summary>
    public static IServiceCollection AddAtisMonitor(this IServiceCollection services) =>
        services
            .AddModule<AtisMonitorService>();
}
