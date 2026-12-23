using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Playback;

namespace VSCSExtension.VatSys.Input;

/// <summary>
/// Replay Last and Replay Coord: the keybinds set in vatSys's Keyboard window, kept in
/// <see cref="ExtensionSettings.Keybinds"/>. Each acts as the SAY AGAIN key does: it pauses or resumes the replay, else
/// plays the newest transmission received (or line call from someone else).
/// </summary>
sealed class ReplayKeybinds(
    PlaybackService playback,
    ExtensionSettings settings,
    ILoggerFactory loggerFactory,
    IErrorWindow errorWindow)
    : IDisposable
{
    readonly Stack<Action> _stopActions = new();
    readonly ILogger _logger = loggerFactory.CreateLogger<ReplayKeybinds>();

    /// <summary>Starts listening for the keybinds, and adds them to the Keyboard window. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        var inputLogger = loggerFactory.CreateLogger<InputPoller>();
        var replay = new InputPoller(() => VatSysBridge.MainForm, ReplayLast, inputLogger);
        replay.SetBinding(settings.Keybinds.ReplayLast);
        replay.Start();
        _stopActions.Push(replay.Dispose);

        var lineCall = new InputPoller(() => VatSysBridge.MainForm, ReplayCoord, inputLogger);
        lineCall.SetBinding(settings.Keybinds.ReplayCoord);
        lineCall.Start();
        _stopActions.Push(lineCall.Dispose);

        var injector = new KeybindInjector(
            () => { },
            loggerFactory.CreateLogger<KeybindInjector>(),
            errorWindow,
            new KeybindInjector.Binding("Replay Last", "sayAgainReplayKeyButton", replay,
                () => settings.Keybinds.ReplayLast,
                value => Save(s => s.Keybinds.ReplayLast = value ?? "")),
            new KeybindInjector.Binding("Replay Coord", "sayAgainReplayCoordKeyButton", lineCall,
                () => settings.Keybinds.ReplayCoord,
                value => Save(s => s.Keybinds.ReplayCoord = value ?? "")));
        injector.Start();
        _stopActions.Push(injector.Dispose);
    }

    void ReplayLast()
    {
        if (!PauseOrResume())
        {
            playback.PlayLatest();
        }
    }

    void ReplayCoord()
    {
        if (!PauseOrResume())
        {
            playback.PlayLatestCoord();
        }
    }

    // Pauses the replay, or resumes it if paused. False if nothing is replaying.
    bool PauseOrResume()
    {
        var playing = playback.GetState().Playing;
        if (playing is null)
        {
            return false;
        }

        if (playing.Paused)
        {
            playback.Resume();
        }
        else
        {
            playback.Pause();
        }

        return true;
    }

    // The change is kept while vatSys runs, even if the file cannot be written
    void Save(Action<ExtensionSettings> change)
    {
        try
        {
            settings.Save(change);
        }
        catch (Exception ex)
        {
            errorWindow.ShowError(_logger, "The keybinds could not be saved.", ex);
        }
    }

    /// <summary>Stops listening, and takes the keybinds out of the Keyboard window, on vatSys's UI thread.</summary>
    public void Dispose() => VatSysThread.Run(() =>
    {
        while (_stopActions.Count > 0)
        {
            try
            {
                _stopActions.Pop()();
            }
            catch
            {
                // Carry on undoing the rest
            }
        }
    });
}
