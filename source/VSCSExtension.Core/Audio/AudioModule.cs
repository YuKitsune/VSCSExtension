using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Audio;

public static class AudioModule
{
    /// <summary>
    /// The media effects and the input meter. Register the effects' settings and an <see cref="IAudioSettings"/> too.
    /// </summary>
    public static IServiceCollection AddAudio(this IServiceCollection services) =>
        services
            .AddModule<AudioEffects>()
            .AddSingleton<IEffectsState>(sp => sp.GetRequiredService<AudioEffects>())
            .AddSingleton<InputLevelMeter>();
}
