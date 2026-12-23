using VSCSExtension.Core.Audio.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Audio;

/// <summary>
/// The microphone's level, for the UIs showing it. It listens to <see cref="IAudioSettings.InputLevel"/> only while a
/// UI is metering, and publishes the loudest level of every interval (<see cref="InputLevelMeasured"/>) for the UIs
/// metering, so a fast stream of levels becomes a steady few a second, and a peak between them is not missed.
/// </summary>
public sealed class InputLevelMeter : IDisposable
{
    readonly IAudioSettings _audio;
    readonly IMessageBus _bus;
    readonly TimeSpan _interval;
    readonly object _lock = new();
    readonly HashSet<string> _clients = new(StringComparer.Ordinal);
    Timer? _timer;
    double _peak;
    bool _heard, _silent = true;
    TimeSpan _quiet;

    // vatSys gives the level less often than every interval, so an interval with none is not silence: only this long
    // with none is (the microphone closed), when the meters are emptied
    static readonly TimeSpan SilenceAfter = TimeSpan.FromMilliseconds(500);

    /// <param name="audio">The level's source.</param>
    /// <param name="bus">Where the levels are published.</param>
    /// <param name="interval">How often to publish; 50 ms if null.</param>
    public InputLevelMeter(
        IAudioSettings audio,
        IMessageBus bus,
        TimeSpan? interval = null)
    {
        _audio = audio;
        _bus = bus;
        _interval = interval ?? TimeSpan.FromMilliseconds(50);
    }

    /// <summary>The UI <paramref name="clientId"/> wants the level.</summary>
    public void Start(string clientId)
    {
        lock (_lock)
        {
            if (_clients.Count > 0)
            {
                _clients.Add(clientId);
                return;
            }

            // Listen first: if the provider cannot, this UI is not left counted as metering, so the next start tries again
            _audio.InputLevel += OnLevel;
            _clients.Add(clientId);
            _peak = 0;
            _heard = false;
            _silent = true;
            _quiet = TimeSpan.Zero;
            _timer = new Timer(_ => Tick(), null, _interval, _interval);
        }
    }

    /// <summary>The UI <paramref name="clientId"/> no longer wants the level, or has gone.</summary>
    public void Stop(string clientId)
    {
        lock (_lock)
        {
            if (!_clients.Remove(clientId) || _clients.Count > 0)
            {
                return;
            }

            StopListening();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_clients.Count == 0)
            {
                return;
            }

            _clients.Clear();
            StopListening();
        }
    }

    void StopListening()
    {
        _audio.InputLevel -= OnLevel;
        _timer?.Dispose();
        _timer = null;
    }

    void OnLevel(double level)
    {
        lock (_lock)
        {
            _peak = Math.Max(_peak, level);
            _heard = true;
        }
    }

    void Tick()
    {
        string[] clients;
        double level;
        lock (_lock)
        {
            if (_clients.Count == 0)
            {
                return;
            }

            if (_heard)
            {
                level = Math.Max(0, Math.Min(1, _peak));
                _peak = 0;
                _heard = false;
                _quiet = TimeSpan.Zero;
                _silent = false;
            }
            else
            {
                // Nothing new: the meters keep the last level, until long enough without one to send a 0, once
                _quiet += _interval;
                if (_silent || _quiet < SilenceAfter)
                {
                    return;
                }

                level = 0;
                _silent = true;
            }

            clients = _clients.ToArray();
        }

        _bus.Publish(new InputLevelMeasured(clients, level));
    }
}
