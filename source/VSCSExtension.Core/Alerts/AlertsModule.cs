using Microsoft.Extensions.DependencyInjection;

namespace VSCSExtension.Core.Alerts;

public static class AlertsModule
{
    /// <summary>Alerts: Blocked and the tones. Register its settings and an <see cref="IAlertOutput"/> too.</summary>
    public static IServiceCollection AddAlerts(this IServiceCollection services) =>
        services
            .AddModule<AlertService>();
}
