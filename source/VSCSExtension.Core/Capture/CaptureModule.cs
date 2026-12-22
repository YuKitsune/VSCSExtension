using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Capture;

public static class CaptureModule
{
    /// <summary>Capture: the pipeline the taps write to, and the context it records with.</summary>
    public static IServiceCollection AddCapture(this IServiceCollection services) =>
        services
            .AddModule<CapturePipeline>()
            .AddSingleton<ICaptureWriter>(sp => sp.GetRequiredService<CapturePipeline>())
            .AddModule<CaptureContextFeed>();
}
