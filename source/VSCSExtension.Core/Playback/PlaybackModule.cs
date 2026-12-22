using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Playback;

public static class PlaybackModule
{
    /// <summary>
    /// Playback: the recordings kept, and their replay. Register its settings (<see cref="ISettingsProvider{T}"/>) too.
    /// </summary>
    public static IServiceCollection AddPlayback(this IServiceCollection services) =>
        services
            .AddModule<PlaybackService>();
}
