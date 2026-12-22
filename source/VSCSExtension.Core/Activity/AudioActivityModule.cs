using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Activity;

public static class AudioActivityModule
{
    /// <summary>Audio activity: what is going on now, which the media effects follow.</summary>
    public static IServiceCollection AddAudioActivity(this IServiceCollection services) =>
        services
            .AddModule<AudioActivityTracker>();
}
