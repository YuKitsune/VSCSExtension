using VSCSExtension.Core.Alerts.Messages;
using System.Media;
using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Alerts;

namespace VSCSExtension.VatSys;

/// <summary>
/// Plays the alert tones through vatSys's alert output, or its primary output if the speaker route is unavailable.
/// Windows' default output is used only if vatSys's audio is unavailable. The tones are made in memory: nothing is
/// read from or written to disk.
/// </summary>
sealed class VatSysAlertOutput(ILogger<VatSysAlertOutput> logger, IErrorWindow errorWindow) : IAlertOutput
{
    bool _reportedFallback;

    // On a background task, one tone at a time
    public void Play(AlertTone tone, float volume)
    {
        var why = TryVatSys(tone, volume);
        if (why is null)
        {
            return;
        }

        if (!_reportedFallback)
        {
            _reportedFallback = true;
            errorWindow.ShowError(logger, $"Alert tones are playing through Windows' default output, not vatSys audio ({why}).");
        }

        using var wav = AlertPlayer.Wav(tone, 48000, 2, volume);
        using var player = new SoundPlayer(wav);
        player.PlaySync();
    }

    // Null when it played, otherwise why not
    static string? TryVatSys(AlertTone tone, float volume)
    {
        var format = VatSysBridge.GetAlertFormat();
        if (format is not { } f)
        {
            return VatSysBridge.ValidateAlertSound() ?? "vatSys audio not started";
        }

        try
        {
            VatSysBridge.PlayAlertSound(AlertPlayer.Samples(tone, f.rate, f.channels, volume), f.rate, f.channels);
            return null;
        }
        catch (Exception ex)
        {
            return ex.GetBaseException().GetType().Name;
        }
    }
}
