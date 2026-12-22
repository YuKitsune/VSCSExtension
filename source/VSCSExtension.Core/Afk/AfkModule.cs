using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Afk;

public static class AfkModule
{
    /// <summary>AFK. Register an <see cref="IRequestBreak"/> too.</summary>
    public static IServiceCollection AddAfk(this IServiceCollection services) =>
        services
            .AddModule<AfkService>();
}
