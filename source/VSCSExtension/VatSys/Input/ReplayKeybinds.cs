using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Messages;

namespace VSCSExtension.VatSys.Input;

/// <summary>
/// Replay Last and Replay Coord: the keybinds set in vatSys's Keyboard window. Publishes <see cref="ReplayKeyPressed"/>
/// when one is pressed, and <see cref="ReplayKeybindsChanged"/> when one is set, for Playback to act on and keep.
/// </summary>
sealed class ReplayKeybinds(PlaybackService playback, IMessageBus bus, ILoggerFactory loggerFactory, IErrorWindow errorWindow)
    : IDisposable
{
    readonly Stack<Action> _stopActions = new();

    // The bindings as last set: on vatSys's UI thread only
    string _replay = "";
    string _lineCallReplay = "";

    /// <summary>Starts listening for the keybinds, and adds them to the Keyboard window. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        var settings = playback.GetSettings();
        _replay = settings.ReplayBinding;
        _lineCallReplay = settings.CoordReplayBinding;

        var inputLogger = loggerFactory.CreateLogger<InputPoller>();
        var replay = new InputPoller(() => VatSysBridge.MainForm,
            () => bus.Publish(new ReplayKeyPressed(ReplayKey.Transmission)), inputLogger);
        replay.SetBinding(_replay);
        replay.Start();
        _stopActions.Push(replay.Dispose);

        var lineCall = new InputPoller(() => VatSysBridge.MainForm,
            () => bus.Publish(new ReplayKeyPressed(ReplayKey.LineCall)), inputLogger);
        lineCall.SetBinding(_lineCallReplay);
        lineCall.Start();
        _stopActions.Push(lineCall.Dispose);

        var injector = new KeybindInjector(
            () => { },
            loggerFactory.CreateLogger<KeybindInjector>(),
            errorWindow,
            new KeybindInjector.Binding("Replay Last", "sayAgainReplayKeyButton", replay,
                () => _replay,
                value =>
                {
                    _replay = value ?? "";
                    Publish();
                }),
            new KeybindInjector.Binding("Replay Coord", "sayAgainReplayCoordKeyButton", lineCall,
                () => _lineCallReplay,
                value =>
                {
                    _lineCallReplay = value ?? "";
                    Publish();
                }));
        injector.Start();
        _stopActions.Push(injector.Dispose);
    }

    void Publish() => bus.Publish(new ReplayKeybindsChanged(_replay, _lineCallReplay));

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
