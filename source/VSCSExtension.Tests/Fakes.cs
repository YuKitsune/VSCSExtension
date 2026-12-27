using VSCSExtension.Core.Alerts.Messages;
using Shouldly;
using VSCSExtension.Core;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Atis.Messages;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Audio.Messages;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radar;
using VSCSExtension.Core.Radar.Messages;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core.Remote.Messages;
using VSCSExtension.Core.Session;
using VSCSExtension.Core.Session.Messages;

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

    /// <summary>Where the lines changing are published, as a real provider does.</summary>
    public IMessageBus? Bus { get; set; }

    public CoordinationLine AddLine(string lineId, LineState state = LineState.Idle, LineType type = LineType.Coldline)
    {
        var line = new CoordinationLine(new LineKey(Id, lineId), [lineId], lineId, type, state, true);
        Lines.Add(line);
        return line;
    }

    public void RaiseLinesChanged() => Bus?.Publish(new ProviderLinesChanged(Id));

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

    /// <summary>Where the stations and transmitting are published, as a real provider does.</summary>
    public IMessageBus? Bus { get; set; }

    public void RaiseStationsChanged() => Bus?.Publish(new RadioStationsChanged(GetStations()));

    public void RaiseTransmittingChanged()
    {
        if (Transmitting)
        {
            Bus?.Publish(new OwnTransmissionStarted());
        }
        else
        {
            Bus?.Publish(new OwnTransmissionEnded());
        }
    }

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

    public bool IsCrossCouplingOn { get; set; }

    public Task CoupleFrequencies(CancellationToken cancellationToken)
    {
        IsCrossCouplingOn = true;
        ReplaceAll(s => s with { IsCrossCoupled = s.Transmit });
        Bus?.Publish(new CrossCouplingChanged(true));
        return Task.CompletedTask;
    }

    public Task UncoupleFrequencies(CancellationToken cancellationToken)
    {
        IsCrossCouplingOn = false;
        ReplaceAll(s => s with { IsCrossCoupled = false });
        Bus?.Publish(new CrossCouplingChanged(false));
        return Task.CompletedTask;
    }

    void ReplaceAll(Func<RadioStation, RadioStation> change)
    {
        for (var i = 0; i < Stations.Count; i++)
        {
            Stations[i] = change(Stations[i]);
        }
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

    /// <summary>Every transmission begun (true) and ended (false), in order.</summary>
    public List<bool> Transmissions { get; } = [];

    /// <summary>The frequency each transmission begun was on alone (null: those with TX on), in order.</summary>
    public List<string?> TransmissionStations { get; } = [];

    public Task BeginTransmitting(string? stationId, CancellationToken cancellationToken)
    {
        Transmissions.Add(true);
        TransmissionStations.Add(stationId);
        return Task.CompletedTask;
    }

    public Task EndTransmitting(CancellationToken cancellationToken)
    {
        Transmissions.Add(false);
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
        if (index < 0)
        {
            throw new KeyNotFoundException(stationId);
        }

        Stations[index] = change(Stations[index]);
    }
}

sealed class FakeSessionProvider : ISessionProvider
{
    public SessionInfo Session { get; set; } = new(true, "ML-BIK_CTR", CanTransmit: true);

    public SessionInfo GetSession() => Session;

    /// <summary>Where the session changing is published, as a real provider does.</summary>
    public IMessageBus? Bus { get; set; }

    public void RaiseSessionChanged() => Bus?.Publish(new SessionChanged(Session));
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
        if (Available)
        {
            On = on;
        }

        return Task.CompletedTask;
    }
}

sealed class FakeSelectedPilotProvider : ISelectedPilotProvider
{
    public SelectedPilot? Pilot { get; private set; }

    public SelectedPilot? GetSelectedPilot() => Pilot;

    /// <summary>Where the selection changing is published, as a real provider does.</summary>
    public IMessageBus? Bus { get; set; }

    public void Select(SelectedPilot? pilot)
    {
        Pilot = pilot;
        Bus?.Publish(new SelectedPilotChanged(pilot));
    }
}

sealed class FakeAlertOutput : IAlertOutput
{
    public List<AlertTone> Played { get; } = [];

    public void Play(AlertTone tone, float volume)
    {
        lock (Played)
        {
            Played.Add(tone);
        }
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

    /// <summary>Where the window's changes are published, as the real window does.</summary>
    public IMessageBus? Bus { get; set; }

    public bool AlwaysOnTop { get; private set; }

    public Task<bool> SetAlwaysOnTop(bool alwaysOnTop, CancellationToken cancellationToken)
    {
        AlwaysOnTop = alwaysOnTop;
        Bus?.Publish(new WindowAlwaysOnTopChanged(alwaysOnTop));
        return Task.FromResult(AlwaysOnTop);
    }

    public Task<bool> IsAlwaysOnTop(CancellationToken cancellationToken) => Task.FromResult(AlwaysOnTop);

    public bool Mini { get; private set; }

    public Task<bool> SetMini(bool mini, CancellationToken cancellationToken)
    {
        Mini = mini;
        Bus?.Publish(new WindowMiniChanged(mini));
        return Task.FromResult(Mini);
    }

    public Task<bool> IsMini(CancellationToken cancellationToken) => Task.FromResult(Mini);

    public void RaiseFullscreenChanged(bool fullscreen)
    {
        Fullscreen = fullscreen;
        Bus?.Publish(new WindowFullscreenChanged(fullscreen));
    }
}

sealed class FakeRemoteAccess : IRemoteAccess
{
    /// <summary>Where the changes are published, as the real remote access does.</summary>
    public IMessageBus? Bus { get; set; }

    public bool Enabled { get; private set; }

    public int Key { get; private set; }

    public RemoteAccessInfo GetInfo() =>
        new(Enabled, Enabled ? [$"http://192.168.1.2:9610/?key=k{Key}"] : []);

    public Task<RemoteAccessInfo> Enable(CancellationToken cancellationToken)
    {
        Key++;
        Enabled = true;
        Bus?.Publish(new RemoteAccessChanged(GetInfo()));
        return Task.FromResult(GetInfo());
    }

    public Task<RemoteAccessInfo> Disable(CancellationToken cancellationToken)
    {
        Enabled = false;
        Bus?.Publish(new RemoteAccessChanged(GetInfo()));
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

    /// <summary>Where the options and devices changing are published, as a real provider does.</summary>
    public IMessageBus? Bus { get; set; }

    public AudioOptions Options { get; private set; } = new(false, false);

    public void ChangeOptions(AudioOptions options)
    {
        Options = options;
        Bus?.Publish(new AudioOptionsChanged(options));
    }

    public AudioOptions GetOptions() => Options;

    public Task<AudioOptions> SetMuteInput(bool value, CancellationToken cancellationToken)
    {
        Options = Options with { MuteInput = value };
        return Task.FromResult(Options);
    }

    public Task<AudioOptions> SetSpeakerTones(bool value, CancellationToken cancellationToken)
    {
        Options = Options with { SpeakerTones = value };
        return Task.FromResult(Options);
    }

    public Task<AudioOptions> SendAllAudioToSpeaker(CancellationToken cancellationToken)
    {
        Options = Options with { IsAllAudioOnSpeaker = true };
        return Task.FromResult(Options);
    }

    public Task<AudioOptions> StopSendingAllAudioToSpeaker(CancellationToken cancellationToken)
    {
        Options = Options with { IsAllAudioOnSpeaker = false };
        return Task.FromResult(Options);
    }

    public void ChangeDevices(AudioDevices devices)
    {
        Devices = devices;
        Bus?.Publish(new AudioDevicesChanged(devices));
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

    /// <summary>
    /// Waits until the bus has handed on every message published before this, and those their subscribers published in
    /// turn (a provider's change, then the module's), a few hops deep.
    /// </summary>
    /// <remarks>The bus hands messages on in order, so once one published now is handed on, those before it are. A
    /// message a subscriber publishes goes after that one, so each round waits for the next hop.</remarks>
    public static void Settle(this IMessageBus bus)
    {
        for (var hop = 0; hop < 4; hop++)
        {
            using var settled = new ManualResetEventSlim();
            using (bus.Subscribe<Settled>(_ => settled.Set()))
            {
                bus.Publish(new Settled());
                settled.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
            }
        }
    }
}

/// <summary>The ATISes on the air and the ATIS monitor, as the test sets them.</summary>
sealed class FakeAtisProvider : IAtisProvider
{
    public List<AtisStation> Stations { get; } = [];
    public uint? ReceiveFrequency { get; set; }
    public List<string> Log { get; } = [];
    public bool Failing { get; set; }

    public Task Listen(AtisStation station, CancellationToken cancellationToken)
    {
        if (Failing)
        {
            return Task.FromException(new InvalidOperationException("vatSys changed"));
        }

        Log.Add($"listen {station.Callsign}");
        ReceiveFrequency = station.Frequency;
        return Task.CompletedTask;
    }

    public Task StopListening(CancellationToken cancellationToken)
    {
        Log.Add("stop");
        ReceiveFrequency = null;
        return Task.CompletedTask;
    }
}
