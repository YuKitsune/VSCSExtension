using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core;

/// <summary>A module, or an adapter, that does something when the extension starts (following vatSys, say).</summary>
/// <remarks>Undone when it is disposed, which the container does in the opposite order.</remarks>
public interface IStartable
{
    void Start();
}

/// <summary>
/// The modules, created and started in the order they are registered. Each module registers its services with
/// <see cref="AddModule{T}"/>, so that the composition root needs no list of them.
/// </summary>
/// <remarks>
/// The bus drops a message that nothing subscribes to, so every module is created before any starts: a module that
/// subscribes then hears an adapter's first messages.
/// </remarks>
public static class Modules
{
    sealed record Module(Type Type);

    /// <summary>
    /// Registers <typeparamref name="T"/> as a singleton that <see cref="StartModules"/> creates, and starts if it is
    /// <see cref="IStartable"/>.
    /// </summary>
    public static IServiceCollection AddModule<T>(this IServiceCollection services) where T : class
    {
        services.AddSingleton<T>();
        services.AddSingleton(new Module(typeof(T)));
        return services;
    }

    /// <summary>Creates every module, then starts those that start, in the order they were registered.</summary>
    public static void StartModules(this IServiceProvider services)
    {
        var modules = services.GetServices<Module>().Select(m => services.GetRequiredService(m.Type)).ToList();
        foreach (var startable in modules.OfType<IStartable>())
        {
            startable.Start();
        }
    }
}
