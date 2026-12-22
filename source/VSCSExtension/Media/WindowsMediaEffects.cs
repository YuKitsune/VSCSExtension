using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Audio;

namespace VSCSExtension.Media;

/// <summary>Gives the media effects Windows's media session (Pause Media) and Discord's volume (Duck Discord).</summary>
sealed class WindowsMediaEffects(AudioEffects effects, ILoggerFactory loggerFactory, IErrorWindow errorWindow)
{
    readonly ILogger _logger = loggerFactory.CreateLogger<WindowsMediaEffects>();

    public void Start()
    {
        try
        {
            effects.EnableMediaPause(new WindowsMedia(loggerFactory.CreateLogger<WindowsMedia>()));
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Pause Media unavailable: {Error}", ex.GetType().Name);
        }

        try
        {
            effects.EnableDiscordDuck(new WindowsAppVolume(loggerFactory.CreateLogger<WindowsAppVolume>()));
            _logger.LogInformation("Duck Discord ready");
        }
        catch (Exception ex)
        {
            errorWindow.ShowError(_logger, "Duck Discord is unavailable. Everything else still works.", ex);
        }
    }
}
