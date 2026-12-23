using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Radio;

public static class RadioModule
{
    /// <summary>
    /// Radio: transmissions from the UIs, and Radio Messages. Register an <see cref="IRadioProvider"/> and an
    /// <see cref="IFrequencyText"/> too.
    /// </summary>
    public static IServiceCollection AddRadio(this IServiceCollection services) =>
        services
            .AddSingleton<Transmitter>()
            .AddModule<RadioMessageService>();
}
