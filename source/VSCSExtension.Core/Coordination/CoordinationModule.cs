using Microsoft.Extensions.DependencyInjection;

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
}
