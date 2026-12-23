using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Radio;

public static class RadioModule
{
    /// <summary>
    /// Radio: push to talk and single-frequency transmissions from the UIs, and Radio Messages. Register an
    /// <see cref="IRadioProvider"/> and an <see cref="IFrequencyText"/> too.
    /// </summary>
    public static IServiceCollection AddRadio(this IServiceCollection services) =>
        services
            .AddSingleton<PushToTalk>()
            .AddSingleton<SingleFrequencyTransmitter>()
            .AddModule<RadioMessageService>();
}
