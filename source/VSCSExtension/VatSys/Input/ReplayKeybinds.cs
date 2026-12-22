using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Playback;

namespace VSCSExtension.VatSys.Input;

/// <summary>
/// Replay Last and Replay Coord: the keybinds set in vatSys's Keyboard window. Each acts as the SAY AGAIN key does: it
/// pauses or resumes the replay, else plays the latest transmission (or line call).
/// </summary>
sealed class ReplayKeybinds(PlaybackService playback, ILoggerFactory loggerFactory, IErrorWindow errorWindow) : IDisposable
{
    readonly Stack<Action> _stopActions = new();

    /// <summary>Starts listening for the keybinds, and adds them to the Keyboard window. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        var inputLogger = loggerFactory.CreateLogger<InputPoller>();
        var replay = new InputPoller(() => VatSysBridge.MainForm, () => PlayPauseLatest(playback.PlayLatest), inputLogger);
        replay.SetBinding(playback.Settings.ReplayBinding);
        replay.Start();
        _stopActions.Push(replay.Dispose);

        var coord = new InputPoller(() => VatSysBridge.MainForm, () => PlayPauseLatest(playback.PlayLatestCoord), inputLogger);
        coord.SetBinding(playback.Settings.CoordReplayBinding);
        coord.Start();
        _stopActions.Push(coord.Dispose);

        // Playback saves the keybinds as they are set
        var injector = new KeybindInjector(
            () => { },
            loggerFactory.CreateLogger<KeybindInjector>(),
            errorWindow,
            new KeybindInjector.Binding("Replay Last", "sayAgainReplayKeyButton", replay,
                () => playback.Settings.ReplayBinding,
                value => playback.UpdateBindings(value, playback.Settings.CoordReplayBinding)),
            new KeybindInjector.Binding("Replay Coord", "sayAgainReplayCoordKeyButton", coord,
                () => playback.Settings.CoordReplayBinding,
                value => playback.UpdateBindings(playback.Settings.ReplayBinding, value)));
        injector.Start();
        _stopActions.Push(injector.Dispose);
    }

    void PlayPauseLatest(Action playLatest)
    {
        var playing = playback.GetState().Playing;
        if (playing is null) playLatest();
        else if (playing.Paused) playback.Resume();
        else playback.Pause();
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
