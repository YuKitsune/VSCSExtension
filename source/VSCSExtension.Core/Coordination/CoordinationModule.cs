using Microsoft.Extensions.DependencyInjection;
using VSCSExtension.Core.Coordination.Atis;

namespace VSCSExtension.Core.Coordination;

public static class CoordinationModule
{
    /// <summary>
    /// Coordination: every provider's lines, the calls on them, and the call history. Register the
    /// providers (<see cref="ICoordinationProvider"/>) too.
    /// </summary>
    public static IServiceCollection AddCoordination(this IServiceCollection services) =>
        services
            .AddModule<CoordinationService>()
            .AddModule<CallHistory>();

    /// <summary>
    /// The ATIS monitor keys: a provider with a key for each voice ATIS on the air, which listens to it. Register the
    /// ATISes and the monitor (<see cref="IAtisProvider"/>) too. Its keys come after the lines of
    /// the providers registered before it.
    /// </summary>
    public static IServiceCollection AddAtisMonitor(this IServiceCollection services) =>
        services
            .AddModule<AtisMonitorService>()
            .AddSingleton<ICoordinationProvider>(sp => sp.GetRequiredService<AtisMonitorService>());
}
