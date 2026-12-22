using Shouldly;
using VSCSExtension.Core;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radar;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core.Session;

namespace VSCSExtension.Tests;

/// <summary>A feature's settings, kept in memory: the last saved, or the defaults.</summary>
sealed class FakeSettingsProvider<T>(T? settings = null) : ISettingsProvider<T> where T : class, new()
{
    public T Settings { get; private set; } = settings ?? new T();

    public T Load() => Settings;

    public void Save(T changed) => Settings = changed;
}

sealed class FakeCoordinationProvider(string id) : ICoordinationProvider
{
    public string Id { get; } = id;

    public List<CoordinationLine> Lines { get; } = [];

    public List<string> Calls { get; } = [];

    public bool Fail { get; set; }

    public IReadOnlyList<CoordinationLine> GetLines() =>
        Fail ? throw new InvalidOperationException("Provider failed") : Lines.ToList();

    public event EventHandler? LinesChanged;

    public CoordinationLine AddLine(string lineId, LineState state = LineState.Idle, LineType type = LineType.Coldline)
    {
        var line = new CoordinationLine(new LineKey(Id, lineId), [lineId], lineId, type, state, true);
        Lines.Add(line);
        return line;
    }

    public void RaiseLinesChanged() => LinesChanged?.Invoke(this, EventArgs.Empty);

    public Task Call(string lineId, CancellationToken cancellationToken)
    {
        Calls.Add($"call {lineId}");
        return Task.CompletedTask;
    }

    public Task Answer(string lineId, CancellationToken cancellationToken)
    {
        Calls.Add($"answer {lineId}");
        return Task.CompletedTask;
    }

    public Task HangUp(string lineId, CancellationToken cancellationToken)
    {
        Calls.Add($"hangup {lineId}");
        return Task.CompletedTask;
    }
}

sealed class FakeRadioProvider : IRadioProvider
{
    public List<RadioStation> Stations { get; } = [];

    public IReadOnlyList<RadioStation> GetStations() => Stations.ToList();

    public bool Transmitting { get; set; }

    public event EventHandler? StationsChanged;

    public event EventHandler? TransmittingChanged;

    public void RaiseStationsChanged() => StationsChanged?.Invoke(this, EventArgs.Empty);

    public void RaiseTransmittingChanged() => TransmittingChanged?.Invoke(this, EventArgs.Empty);

    public Task SetReceive(string stationId, bool receive, CancellationToken cancellationToken)
    {
        Replace(stationId, s => s with { Receive = receive });
        return Task.CompletedTask;
    }

    public Task SetTransmit(string stationId, bool transmit, CancellationToken cancellationToken)
    {
        Replace(stationId, s => s with { Transmit = transmit });
        return Task.CompletedTask;
    }

    public List<StationOption> Options { get; } = [];

    public List<string> Added { get; } = [];

    public Task<IReadOnlyList<StationOption>> GetStationOptions(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StationOption>>(Options.ToList());

    public Task AddStation(string stationName, bool group, CancellationToken cancellationToken)
    {
        Added.Add(group ? $"{stationName} (group)" : stationName);
        return Task.CompletedTask;
    }

    /// <summary>Every press (true) and release (false) of push to talk, in order.</summary>
    public List<bool> PushToTalk { get; } = [];

    public Task SetPushToTalk(bool pressed, CancellationToken cancellationToken)
    {
        PushToTalk.Add(pressed);
        return Task.CompletedTask;
    }

    public List<(string StationId, bool Held)> Holds { get; } = [];

    /// <summary>When set, pressing a Tx key fails with this.</summary>
    public Exception? HoldFails { get; set; }

    public Task HoldTransmit(string stationId, bool held, CancellationToken cancellationToken)
    {
        if (held && HoldFails is not null)
            return Task.FromException(HoldFails);

        Holds.Add((stationId, held));
        return Task.CompletedTask;
    }

    public Task RemoveStation(string stationId, CancellationToken cancellationToken)
    {
        Stations.RemoveAll(s => s.Id == stationId);
        return Task.CompletedTask;
    }

    void Replace(string stationId, Func<RadioStation, RadioStation> change)
    {
        var index = Stations.FindIndex(s => s.Id == stationId);
        if (index < 0) throw new KeyNotFoundException(stationId);
        Stations[index] = change(Stations[index]);
    }
}

sealed class FakeSessionProvider : ISessionProvider
{
    public SessionInfo Session { get; set; } = new(true, "ML-BIK_CTR", CanTransmit: true);

    public SessionInfo GetSession() => Session;

    public event EventHandler? SessionChanged;

    public void RaiseSessionChanged() => SessionChanged?.Invoke(this, EventArgs.Empty);
}

sealed class FakeRequestBreak : IRequestBreak
{
    public bool Available { get; set; } = true;

    public bool On { get; set; }

    /// <summary>Set, the first time Request Break is set.</summary>
    public ManualResetEventSlim Setting { get; } = new();

    /// <summary>While null or set, Request Break is set at once; otherwise, setting it waits for this, as for vatSys.</summary>
    public ManualResetEventSlim? Gate { get; set; }

    public Task Set(bool on, CancellationToken cancellationToken)
    {
        Setting.Set();
        Gate?.Wait();
        if (Available) On = on;
        return Task.CompletedTask;
    }
}

sealed class FakeSelectedPilotProvider : ISelectedPilotProvider
{
    public SelectedPilot? Pilot { get; private set; }

    public SelectedPilot? GetSelectedPilot() => Pilot;

    public event EventHandler? SelectedPilotChanged;

    public void Select(SelectedPilot? pilot)
    {
        Pilot = pilot;
        SelectedPilotChanged?.Invoke(this, EventArgs.Empty);
    }
}

sealed class FakeAlertOutput : IAlertOutput
{
    public List<AlertTone> Played { get; } = [];

    public void Play(AlertTone tone, float volume)
    {
        lock (Played) Played.Add(tone);
    }
}

sealed class FakeDesktopWindow : IDesktopWindow
{
    public double Zoom { get; private set; } = 1;
    public bool Fullscreen { get; private set; }

    public Task<double> ChangeZoom(ZoomChange change, CancellationToken cancellationToken)
    {
        Zoom = change switch
        {
            ZoomChange.Increase => Zoom + 0.05,
            ZoomChange.Decrease => Zoom - 0.05,
            _ => 1,
        };
        return Task.FromResult(Zoom);
    }

    public Task<bool> SetFullscreen(bool fullscreen, CancellationToken cancellationToken)
    {
        Fullscreen = fullscreen;
        return Task.FromResult(Fullscreen);
    }

    public Task<double> GetZoom(CancellationToken cancellationToken) => Task.FromResult(Zoom);

    public Task<bool> IsFullscreen(CancellationToken cancellationToken) => Task.FromResult(Fullscreen);

    public event Action<bool>? FullscreenChanged;

    public bool AlwaysOnTop { get; private set; }

    public event Action<bool>? AlwaysOnTopChanged;

    public Task<bool> SetAlwaysOnTop(bool alwaysOnTop, CancellationToken cancellationToken)
    {
        AlwaysOnTop = alwaysOnTop;
        AlwaysOnTopChanged?.Invoke(alwaysOnTop);
        return Task.FromResult(AlwaysOnTop);
    }

    public Task<bool> IsAlwaysOnTop(CancellationToken cancellationToken) => Task.FromResult(AlwaysOnTop);

    public bool Mini { get; private set; }

    public event Action<bool>? MiniChanged;

    public Task<bool> SetMini(bool mini, CancellationToken cancellationToken)
    {
        Mini = mini;
        MiniChanged?.Invoke(mini);
        return Task.FromResult(Mini);
    }

    public Task<bool> IsMini(CancellationToken cancellationToken) => Task.FromResult(Mini);

    public void RaiseFullscreenChanged(bool fullscreen)
    {
        Fullscreen = fullscreen;
        FullscreenChanged?.Invoke(fullscreen);
    }
}

sealed class FakeRemoteAccess : IRemoteAccess
{
    public bool Enabled { get; private set; }

    public int Key { get; private set; }

    public RemoteAccessInfo GetInfo() =>
        new(Enabled, Enabled ? [$"http://192.168.1.2:9610/?key=k{Key}"] : []);

    public Task<RemoteAccessInfo> Enable(CancellationToken cancellationToken)
    {
        Key++;
        Enabled = true;
        return Task.FromResult(GetInfo());
    }

    public Task<RemoteAccessInfo> Disable(CancellationToken cancellationToken)
    {
        Enabled = false;
        return Task.FromResult(GetInfo());
    }

}

sealed class FakeLineColourProvider(LineColours? colours) : ILineColourProvider
{
    public LineColours? GetLineColours() => colours;
}

sealed class FakeAudioSettings : IAudioSettings
{
    public AudioVolumes Volumes { get; private set; } = new(0.5, 0.5, 0.5, 0.5, 0.5);

    public AudioDevices Devices { get; private set; } =
        new([new("mic", "Microphone")], [new("headset", "Headset"), new("speakers", "Speakers")], "mic", "headset");

    public event Action<double>? InputLevel;

    public event EventHandler? DevicesChanged;

    public AudioKeys Keys { get; private set; } = new(false, false);

    public event EventHandler? KeysChanged;

    public void ChangeKeys(AudioKeys keys)
    {
        Keys = keys;
        KeysChanged?.Invoke(this, EventArgs.Empty);
    }

    public AudioKeys GetKeys() => Keys;

    public Task<AudioKeys> SetMuteInput(bool value, CancellationToken cancellationToken)
    {
        Keys = Keys with { MuteInput = value };
        return Task.FromResult(Keys);
    }

    public Task<AudioKeys> SetSpeakerTones(bool value, CancellationToken cancellationToken)
    {
        Keys = Keys with { SpeakerTones = value };
        return Task.FromResult(Keys);
    }

    public void ChangeDevices(AudioDevices devices)
    {
        Devices = devices;
        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool HasLevelListeners => InputLevel is not null;

    public void RaiseLevel(double level) => InputLevel?.Invoke(level);

    public Task<AudioVolumes> GetVolumes(CancellationToken cancellationToken) => Task.FromResult(Volumes);

    public Task<AudioVolumes> SetVolume(VolumeKind kind, double position, CancellationToken cancellationToken)
    {
        Volumes = kind switch
        {
            VolumeKind.Radio => Volumes with { Radio = position },
            VolumeKind.Microphone => Volumes with { Microphone = position },
            VolumeKind.Coordination => Volumes with { Coordination = position },
            VolumeKind.Tones => Volumes with { Tones = position },
            _ => Volumes with { Alerts = position },
        };
        return Task.FromResult(Volumes);
    }

    public Task<AudioDevices> GetDevices(CancellationToken cancellationToken) => Task.FromResult(Devices);

    public Task<AudioDevices> SetDevice(AudioDeviceKind kind, string id, CancellationToken cancellationToken)
    {
        Devices = kind switch
        {
            AudioDeviceKind.Input => Devices with { Input = id },
            AudioDeviceKind.Output => Devices with { Output = id },
            _ => Devices with { Speaker = id == "" ? null : id },
        };
        return Task.FromResult(Devices);
    }

    public Task<AudioDevices> SetRealisticHf(bool value, CancellationToken cancellationToken)
    {
        Devices = Devices with { RealisticHf = value };
        return Task.FromResult(Devices);
    }
}

static class MessageBusExtensions
{
    sealed record Settled;

    /// <summary>Waits until the bus has handed on every message published before this.</summary>
    /// <remarks>The bus hands messages on in order, so once one published now is handed on, those before it are.</remarks>
    public static void Settle(this IMessageBus bus)
    {
        using var settled = new ManualResetEventSlim();
        using (bus.Subscribe<Settled>(_ => settled.Set()))
        {
            bus.Publish(new Settled());
            settled.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
        }
    }
}
