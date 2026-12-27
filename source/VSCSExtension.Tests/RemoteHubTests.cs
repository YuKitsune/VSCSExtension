using VSCSExtension.Core.Alerts.Messages;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Atis.Messages;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Radar;
using VSCSExtension.Core.Radar.Messages;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core.Session.Messages;

using VSCSExtension.Core.Capture.Messages;

namespace VSCSExtension.Tests;

public class RemoteHubTests
{
    readonly FakeCoordinationProvider _vatSys = new("vatsys");
    readonly FakeRadioProvider _radio = new();
    readonly FakeSessionProvider _session = new();
    readonly FakeSelectedPilotProvider _selectedPilot = new();
    readonly FakeRequestBreak _requestBreak = new();
    readonly FakeAtisProvider _atis = new();
    readonly MessageBus _bus = new(NullLogger<MessageBus>.Instance);
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 4, 0, 0, TimeSpan.Zero));
    PlaybackService? _playback;
    AtisMonitorService? _atisMonitor;

    public RemoteHubTests()
    {
        // The fakes publish as the real providers do
        _vatSys.Bus = _radio.Bus = _session.Bus = _selectedPilot.Bus = _bus;
    }

    readonly FakeSettingsProvider<UiPreferences> _uiPreferencesStore = new();

    RemoteHub CreateHub(
        IAudioSettings? audio = null,
        IDesktopWindow? window = null,
        IRemoteAccess? remoteAccess = null,
        ILineColourProvider? lineColours = null)
    {
        audio ??= new FakeAudioSettings();
        if (audio is FakeAudioSettings fakeAudio)
        {
            fakeAudio.Bus = _bus;
        }

        if (window is FakeDesktopWindow fakeWindow)
        {
            fakeWindow.Bus = _bus;
        }

        if (remoteAccess is FakeRemoteAccess fakeRemoteAccess)
        {
            fakeRemoteAccess.Bus = _bus;
        }

        var coordination = new CoordinationService([_vatSys], _bus, new FakeSettingsProvider<CoordinationSettings>());
        var calls = new CallHistory(_time, _bus);
        var afk = new AfkService(_requestBreak, _bus, _time, NullLogger<AfkService>.Instance);
        var playback = _playback = new PlaybackService(new FakeSettingsProvider<PlaybackSettings>(), _bus, _time,
            NullLogger<PlaybackService>.Instance);
        var alerts = new AlertService(new FakeSettingsProvider<AlertSettings>(), new FakeAlertOutput(), _bus, _time,
            NullLogger<AlertService>.Instance);
        var effects = new AudioEffects(new FakeSettingsProvider<EffectsSettings>(), _bus, _time,
            NullLogger<AudioEffects>.Instance);
        var atis = _atisMonitor = new AtisMonitorService(_atis, _bus, NullLogger<AtisMonitorService>.Instance);
        var uiPreferences = new UiPreferenceStore(_uiPreferencesStore, _bus);
        return new RemoteHub(coordination, calls, _radio, new Transmitter(_radio), _session, _selectedPilot, audio,
            new InputLevelMeter(audio, _bus), playback, afk, alerts, effects, atis, uiPreferences, _bus, window,
            remoteAccess, lineColours);
    }

    static async Task<JsonElement> Send(RemoteHub hub, string message)
    {
        var reply = await hub.HandleMessage(message, CancellationToken.None);
        reply.ShouldNotBeNull();
        return JsonDocument.Parse(reply).RootElement;
    }

    [Fact]
    public async Task TheUiPreferences_AreKeptAsSent_SavedAndToldToEveryUi_AndInTheState()
    {
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        var kept = await Send(
            hub,
            """{"type":"invoke","id":"1","cmd":"ui_set_preferences","args":{"settings":{"radioKeys":"full","n":[1,2]}}}""");
        _bus.Settle();

        kept.GetProperty("data").GetProperty("radioKeys").GetString().ShouldBe("full");
        kept.GetProperty("data").GetProperty("n").GetArrayLength().ShouldBe(2);
        _uiPreferencesStore.Settings.Values["radioKeys"].GetString().ShouldBe("full");
        hub.GetState().UiPreferences.Values["radioKeys"].GetString().ShouldBe("full");
        events.Where(e => e.GetProperty("name").GetString() == "ui:preferences")
            .Select(e => e.GetProperty("payload").GetProperty("radioKeys").GetString())
            .ShouldBe(["full"]);
    }

    [Fact]
    public async Task Ping_IsAnsweredWithPong()
    {
        using var hub = CreateHub();

        var reply = await Send(hub, """{"type":"ping"}""");

        reply.GetProperty("type").GetString().ShouldBe("pong");
    }

    [Fact]
    public async Task GetState_ReturnsTheSessionLinesAndStations()
    {
        _vatSys.AddLine("BN-ISA_CTR", LineState.Incoming, LineType.Hotline);
        _radio.Stations.Add(new RadioStation("1", "ML-BIK_CTR", 132_200_000, true, true, false, []));
        _radio.Transmitting = true;
        _radio.RaiseTransmittingChanged();
        using var hub = CreateHub();

        var reply = await Send(hub, """{"type":"invoke","id":"7","cmd":"state_get"}""");

        reply.GetProperty("id").GetString().ShouldBe("7");
        reply.GetProperty("ok").GetBoolean().ShouldBeTrue();
        var data = reply.GetProperty("data");
        data.GetProperty("session").GetProperty("callsign").GetString().ShouldBe("ML-BIK_CTR");
        data.GetProperty("session").GetProperty("canTransmit").GetBoolean().ShouldBeTrue();
        var line = data.GetProperty("lines")[0];
        line.GetProperty("key").GetProperty("provider").GetString().ShouldBe("vatsys");
        line.GetProperty("key").GetProperty("id").GetString().ShouldBe("BN-ISA_CTR");
        line.GetProperty("type").GetString().ShouldBe("hotline");
        line.GetProperty("state").GetString().ShouldBe("incoming");
        data.GetProperty("stations")[0].GetProperty("frequency").GetUInt32().ShouldBe(132_200_000u);
        data.GetProperty("transmitting").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task CoordinationCommands_GoToTheProvider()
    {
        using var hub = CreateHub();

        await Send(hub, """{"type":"invoke","id":"1","cmd":"coordination_call","args":{"provider":"vatsys","id":"a"}}""");
        await Send(hub, """{"type":"invoke","id":"2","cmd":"coordination_answer","args":{"provider":"vatsys","id":"b"}}""");
        await Send(hub, """{"type":"invoke","id":"3","cmd":"coordination_hangup","args":{"provider":"vatsys","id":"c"}}""");

        _vatSys.Calls.ShouldBe(["call a", "answer b", "hangup c"]);
    }

    [Fact]
    public async Task RadioCommands_ChangeTheStation()
    {
        _radio.Stations.Add(new RadioStation("1", "ML-BIK_CTR", 132_200_000, false, false, false, []));
        using var hub = CreateHub();

        await Send(hub, """{"type":"invoke","id":"1","cmd":"radio_set_rx","args":{"id":"1","value":true}}""");
        await Send(hub, """{"type":"invoke","id":"2","cmd":"radio_set_tx","args":{"id":"1","value":true}}""");

        _radio.Stations[0].Receive.ShouldBeTrue();
        _radio.Stations[0].Transmit.ShouldBeTrue();
    }

    [Fact]
    public async Task Coupling_AndUncoupling_GoToTheRadio_AndAreToldToEveryUi()
    {
        _radio.Stations.Add(new RadioStation("1", "BIK", 132_200_000, true, true, false, []));
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        await Send(hub, """{"type":"invoke","id":"1","cmd":"radio_couple"}""");
        var coupled = _radio.Stations[0].IsCrossCoupled;
        var isOnInState = hub.GetState().IsCrossCouplingOn;
        _bus.Settle();
        await Send(hub, """{"type":"invoke","id":"2","cmd":"radio_uncouple"}""");

        coupled.ShouldBeTrue();
        isOnInState.ShouldBeTrue();
        _radio.Stations[0].IsCrossCoupled.ShouldBeFalse();
        hub.GetState().IsCrossCouplingOn.ShouldBeFalse();
        _bus.Settle();
        events.Where(e => e.GetProperty("name").GetString() == "radio:cross-coupling")
            .Select(e => e.GetProperty("payload").GetBoolean())
            .ShouldBe([true, false]);
    }

    [Fact]
    public async Task TheCallSettings_AreApplied_AndToldToEveryUi_AndInTheState()
    {
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        var applied = await Send(
            hub,
            """{"type":"invoke","id":"1","cmd":"coordination_set_settings","args":{"settings":{"canHaveSimultaneousCalls":false}}}""");
        _bus.Settle();

        applied.GetProperty("data").GetProperty("canHaveSimultaneousCalls").GetBoolean().ShouldBeFalse();
        hub.GetState().CoordinationSettings.CanHaveSimultaneousCalls.ShouldBeFalse();
        events.Where(e => e.GetProperty("name").GetString() == "coordination:settings")
            .Select(e => e.GetProperty("payload").GetProperty("canHaveSimultaneousCalls").GetBoolean())
            .ShouldBe([false]);
    }

    [Fact]
    public async Task AllAudioOnTheSpeaker_IsSent_AndStopped_AndToldToEveryUi()
    {
        var audio = new FakeAudioSettings();
        using var hub = CreateHub(audio: audio);
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        var sent = await Send(hub, """{"type":"invoke","id":"1","cmd":"audio_send_all_to_speaker"}""");
        var stopped = await Send(hub, """{"type":"invoke","id":"2","cmd":"audio_stop_sending_all_to_speaker"}""");

        sent.GetProperty("data").GetProperty("isAllAudioOnSpeaker").GetBoolean().ShouldBeTrue();
        stopped.GetProperty("data").GetProperty("isAllAudioOnSpeaker").GetBoolean().ShouldBeFalse();
        events.Where(e => e.GetProperty("name").GetString() == "audio:options")
            .Select(e => e.GetProperty("payload").GetProperty("isAllAudioOnSpeaker").GetBoolean())
            .ShouldBe([true, false]);
    }

    [Fact]
    public async Task AFailedCommand_IsAnsweredWithAnError()
    {
        using var hub = CreateHub();

        var unknown = await Send(hub, """{"type":"invoke","id":"1","cmd":"nope"}""");
        var missingArgs = await Send(hub, """{"type":"invoke","id":"2","cmd":"coordination_call"}""");

        unknown.GetProperty("ok").GetBoolean().ShouldBeFalse();
        unknown.GetProperty("error").GetString().ShouldNotBeNullOrEmpty();
        missingArgs.GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task AnInvalidMessage_HasNoReply()
    {
        using var hub = CreateHub();

        (await hub.HandleMessage("not json", CancellationToken.None)).ShouldBeNull();
        (await hub.HandleMessage("""{"type":"unknown"}""", CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public void Changes_AreBroadcastAsEvents()
    {
        _vatSys.AddLine("a", LineState.Connected);
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement);

        _vatSys.RaiseLinesChanged();
        _radio.RaiseStationsChanged();
        _radio.RaiseTransmittingChanged();
        _session.RaiseSessionChanged();
        _bus.Settle();

        // The lines take two hops (the provider, then Coordination), so they may come after the others
        var names = events.Select(e => e.GetProperty("name").GetString()).ToList();
        // The connected line is a call, too
        names.ShouldBe(
            ["coordination:lines", "calls:history", "radio:stations", "radio:transmitting", "session"],
            ignoreOrder: true);
        events.ShouldAllBe(e => e.GetProperty("type").GetString() == "event");
        events[names.IndexOf("coordination:lines")].GetProperty("payload")[0].GetProperty("state").GetString().ShouldBe("connected");
    }

    [Fact]
    public void Dispose_StopsTheBroadcasts()
    {
        var hub = CreateHub();
        var broadcasts = 0;
        hub.Broadcast += _ => broadcasts++;

        hub.Dispose();
        _vatSys.RaiseLinesChanged();
        _bus.Settle();

        broadcasts.ShouldBe(0);
    }

    [Fact]
    public async Task WindowCommands_GoToTheDesktopWindow()
    {
        var window = new FakeDesktopWindow();
        using var hub = CreateHub(window: window);

        var zoom = await Send(hub, """{"type":"invoke","id":"1","cmd":"window_zoom","args":{"change":"decrease"}}""");
        var fullscreen = await Send(hub, """{"type":"invoke","id":"2","cmd":"window_set_fullscreen","args":{"value":true}}""");
        var isFullscreen = await Send(hub, """{"type":"invoke","id":"3","cmd":"window_get_fullscreen"}""");
        var zoomNow = await Send(hub, """{"type":"invoke","id":"4","cmd":"window_get_zoom"}""");

        zoom.GetProperty("data").GetDouble().ShouldBe(0.95, 0.0001);
        fullscreen.GetProperty("data").GetBoolean().ShouldBeTrue();
        isFullscreen.GetProperty("data").GetBoolean().ShouldBeTrue();
        zoomNow.GetProperty("data").GetDouble().ShouldBe(0.95, 0.0001);
    }

    [Fact]
    public void FullscreenChanged_IsBroadcast()
    {
        var window = new FakeDesktopWindow();
        using var hub = CreateHub(window: window);
        var sent = new List<string>();
        hub.Broadcast += sent.Add;

        window.RaiseFullscreenChanged(true);
        _bus.Settle();

        var message = JsonDocument.Parse(sent.ShouldHaveSingleItem()).RootElement;
        message.GetProperty("name").GetString().ShouldBe("window:fullscreen");
        message.GetProperty("payload").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task WindowCommands_FailWithoutADesktopWindow()
    {
        using var hub = CreateHub();

        var reply = await Send(hub, """{"type":"invoke","id":"1","cmd":"window_zoom","args":{"change":"increase"}}""");

        reply.GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task RemoteAccessCommands_GoToRemoteAccess()
    {
        var remoteAccess = new FakeRemoteAccess();
        using var hub = CreateHub(remoteAccess: remoteAccess);

        var before = await Send(hub, """{"type":"invoke","id":"1","cmd":"remote_access_get"}""");
        var after = await Send(hub, """{"type":"invoke","id":"2","cmd":"remote_access_enable"}""");

        before.GetProperty("data").GetProperty("enabled").GetBoolean().ShouldBeFalse();
        after.GetProperty("data").GetProperty("enabled").GetBoolean().ShouldBeTrue();
        after.GetProperty("data").GetProperty("urls")[0].GetString().ShouldBe("http://192.168.1.2:9610/?key=k1");
    }

    [Fact]
    public async Task RemoteAccess_TurnsOff_AndTurnsOnWithANewKey()
    {
        var remoteAccess = new FakeRemoteAccess();
        using var hub = CreateHub(remoteAccess: remoteAccess);
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        await Send(hub, """{"type":"invoke","id":"1","cmd":"remote_access_enable"}""");
        var disabled = await Send(hub, """{"type":"invoke","id":"2","cmd":"remote_access_disable"}""");
        var enabled = await Send(hub, """{"type":"invoke","id":"3","cmd":"remote_access_enable"}""");
        _bus.Settle();

        disabled.GetProperty("data").GetProperty("enabled").GetBoolean().ShouldBeFalse();
        enabled.GetProperty("data").GetProperty("urls")[0].GetString().ShouldBe("http://192.168.1.2:9610/?key=k2");
        // Every UI hears of each change, once
        events.Where(e => e.GetProperty("name").GetString() == "remote_access")
            .Select(e => e.GetProperty("payload").GetProperty("enabled").GetBoolean())
            .ShouldBe([true, false, true]);
    }

    [Fact]
    public async Task Volumes_AreSetByKind()
    {
        var audio = new FakeAudioSettings();
        using var hub = CreateHub(audio: audio);

        var reply = await Send(hub, """{"type":"invoke","id":"1","cmd":"audio_set_volume","args":{"kind":"tones","value":0.25}}""");
        var unknown = await Send(hub, """{"type":"invoke","id":"2","cmd":"audio_set_volume","args":{"kind":"loud","value":1}}""");

        audio.Volumes.Tones.ShouldBe(0.25);
        reply.GetProperty("data").GetProperty("tones").GetDouble().ShouldBe(0.25);
        reply.GetProperty("data").GetProperty("radio").GetDouble().ShouldBe(0.5);
        unknown.GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task AudioDevices_AreChosenById()
    {
        var audio = new FakeAudioSettings();
        using var hub = CreateHub(audio: audio);

        var reply = await Send(hub, """{"type":"invoke","id":"1","cmd":"audio_set_device","args":{"kind":"output","id":"speakers"}}""");

        audio.Devices.Output.ShouldBe("speakers");
        var data = reply.GetProperty("data");
        data.GetProperty("output").GetString().ShouldBe("speakers");
        data.GetProperty("outputs")[1].GetProperty("name").GetString().ShouldBe("Speakers");
    }

    [Fact]
    public async Task InputLevel_GoesOnlyToTheUisMetering_WhileTheyAre()
    {
        var audio = new FakeAudioSettings();
        using var hub = CreateHub(audio: audio);
        var sent = new System.Collections.Concurrent.ConcurrentQueue<(string[] Clients, string Message)>();
        hub.Send += (clients, message) => sent.Enqueue((clients.ToArray(), message));

        await hub.HandleMessage("""{"type":"invoke","id":"1","cmd":"audio_meter_start"}""", "tablet", CancellationToken.None);
        audio.HasLevelListeners.ShouldBeTrue();
        audio.RaiseLevel(0.4);
        audio.RaiseLevel(0.95);
        audio.RaiseLevel(0.2);

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (sent.IsEmpty && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        sent.TryDequeue(out var first).ShouldBeTrue();
        first.Clients.ShouldBe(["tablet"]);
        using var json = JsonDocument.Parse(first.Message);
        json.RootElement.GetProperty("name").GetString().ShouldBe("audio:input_level");
        json.RootElement.GetProperty("payload").GetDouble().ShouldBe(0.95, 0.0001);

        await hub.ClientDisconnected("tablet");
        audio.HasLevelListeners.ShouldBeFalse();
    }

    [Fact]
    public async Task AudioChanges_AreToldToEveryUi()
    {
        var audio = new FakeAudioSettings();
        using var hub = CreateHub(audio: audio);
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        await Send(hub, """{"type":"invoke","id":"1","cmd":"audio_set_volume","args":{"kind":"radio","value":0.75}}""");
        audio.ChangeDevices(audio.Devices with { Output = "speakers" });
        _bus.Settle();

        var volumes = events.Single(e => e.GetProperty("name").GetString() == "audio:volumes");
        volumes.GetProperty("payload").GetProperty("radio").GetDouble().ShouldBe(0.75);
        var devices = events.Single(e => e.GetProperty("name").GetString() == "audio:devices");
        devices.GetProperty("payload").GetProperty("output").GetString().ShouldBe("speakers");
    }

    [Fact]
    public async Task Speaker_AndRealisticHf_AreSet()
    {
        var audio = new FakeAudioSettings();
        using var hub = CreateHub(audio: audio);

        var speaker = await Send(hub, """{"type":"invoke","id":"1","cmd":"audio_set_device","args":{"kind":"speaker","id":"speakers"}}""");
        var hf = await Send(hub, """{"type":"invoke","id":"2","cmd":"audio_set_realistic_hf","args":{"value":true}}""");
        var none = await Send(hub, """{"type":"invoke","id":"3","cmd":"audio_set_device","args":{"kind":"speaker","id":""}}""");

        speaker.GetProperty("data").GetProperty("speaker").GetString().ShouldBe("speakers");
        hf.GetProperty("data").GetProperty("realisticHf").GetBoolean().ShouldBeTrue();
        none.GetProperty("data").GetProperty("speaker").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task AudioOptions_AreInTheState_AreSet_AndToldToEveryUi()
    {
        var audio = new FakeAudioSettings();
        using var hub = CreateHub(audio: audio);
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        var state = await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}""");
        var muted = await Send(hub, """{"type":"invoke","id":"2","cmd":"audio_set_mute_input","args":{"value":true}}""");
        var tones = await Send(hub, """{"type":"invoke","id":"3","cmd":"audio_set_speaker_tones","args":{"value":true}}""");
        audio.ChangeOptions(new AudioOptions(false, true));
        _bus.Settle();

        state.GetProperty("data").GetProperty("audioOptions").GetProperty("muteInput").GetBoolean().ShouldBeFalse();
        muted.GetProperty("data").GetProperty("muteInput").GetBoolean().ShouldBeTrue();
        tones.GetProperty("data").GetProperty("speakerTones").GetBoolean().ShouldBeTrue();
        var options = events.Where(e => e.GetProperty("name").GetString() == "audio:options")
            .Select(e => e.GetProperty("payload").GetProperty("muteInput").GetBoolean())
            .ToList();
        options.ShouldBe([true, true, false]);
    }

    [Fact]
    public async Task AlwaysOnTop_IsSet_AndToldToEveryUi()
    {
        var window = new FakeDesktopWindow();
        using var hub = CreateHub(window: window);
        var events = new List<string>();
        hub.Broadcast += events.Add;

        var reply = await Send(hub, """{"type":"invoke","id":"1","cmd":"window_set_always_on_top","args":{"value":true}}""");
        _bus.Settle();

        window.AlwaysOnTop.ShouldBeTrue();
        reply.GetProperty("data").GetBoolean().ShouldBeTrue();
        events.ShouldContain(e => e.Contains("\"window:always_on_top\"") && e.Contains("\"payload\":true"));
    }

    [Fact]
    public async Task Mini_IsSet_AndToldToEveryUi()
    {
        var window = new FakeDesktopWindow();
        using var hub = CreateHub(window: window);
        var events = new List<string>();
        hub.Broadcast += events.Add;

        var on = await Send(hub, """{"type":"invoke","id":"1","cmd":"window_set_mini","args":{"value":true}}""");
        var get = await Send(hub, """{"type":"invoke","id":"2","cmd":"window_get_mini"}""");
        _bus.Settle();

        window.Mini.ShouldBeTrue();
        on.GetProperty("data").GetBoolean().ShouldBeTrue();
        get.GetProperty("data").GetBoolean().ShouldBeTrue();
        events.ShouldContain(e => e.Contains("\"window:mini\"") && e.Contains("\"payload\":true"));
    }

    [Fact]
    public async Task GetState_IncludesTheLineColours()
    {
        var colours = new LineColours("#ebeb00", "#00eb00", "#00ebeb", "#5b447a");
        using var hub = CreateHub(lineColours: new FakeLineColourProvider(colours));

        var reply = await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}""");

        var data = reply.GetProperty("data").GetProperty("lineColours");
        data.GetProperty("hotline").GetString().ShouldBe("#ebeb00");
        data.GetProperty("openColdline").GetString().ShouldBe("#5b447a");
    }

    [Fact]
    public async Task AddingStations_GoesToTheRadio()
    {
        _radio.Options.Add(new StationOption("SY-N_APP", "SAN"));
        using var hub = CreateHub();

        var options = await Send(hub, """{"type":"invoke","id":"1","cmd":"radio_station_options"}""");
        await Send(hub, """{"type":"invoke","id":"2","cmd":"radio_add","args":{"name":"SY-N_APP","group":true}}""");

        var option = options.GetProperty("data")[0];
        option.GetProperty("callsign").GetString().ShouldBe("SY-N_APP");
        option.GetProperty("positionId").GetString().ShouldBe("SAN");
        _radio.Added.ShouldBe(["SY-N_APP (group)"]);
    }

    [Fact]
    public async Task StationOptions_OfferTheAdditionalFrequencies()
    {
        _radio.Options.Add(new StationOption("GUARD", null, 121_500_000, StationSource.Additional));
        using var hub = CreateHub();

        var options = await Send(hub, """{"type":"invoke","id":"1","cmd":"radio_station_options"}""");

        var option = options.GetProperty("data")[0];
        option.GetProperty("callsign").GetString().ShouldBe("GUARD");
        option.GetProperty("positionId").ValueKind.ShouldBe(JsonValueKind.Null);
        option.GetProperty("frequency").GetUInt32().ShouldBe(121_500_000u);
        option.GetProperty("source").GetString().ShouldBe("additional");
    }

    [Fact]
    public async Task RemovingAStation_GoesToTheRadio()
    {
        _radio.Stations.Add(new RadioStation("1", "BIK", 132_200_000, true, false, false, []));
        using var hub = CreateHub();

        await Send(hub, """{"type":"invoke","id":"1","cmd":"radio_remove","args":{"id":"1"}}""");

        _radio.Stations.ShouldBeEmpty();
    }

    [Fact]
    public async Task ATransmission_GoesOnWhileAnyUiIsTransmitting()
    {
        using var hub = CreateHub();
        const string begin = """{"type":"invoke","id":"1","cmd":"radio_transmit_begin","args":{}}""";
        const string end = """{"type":"invoke","id":"2","cmd":"radio_transmit_end","args":{}}""";

        await hub.HandleMessage(begin, "ipad", CancellationToken.None);
        await hub.HandleMessage(begin, "desktop", CancellationToken.None);
        await hub.HandleMessage(end, "ipad", CancellationToken.None);
        _radio.Transmissions.ShouldBe([true]);

        await hub.HandleMessage(end, "desktop", CancellationToken.None);
        _radio.Transmissions.ShouldBe([true, false]);
    }

    [Fact]
    public async Task ATransmission_Ends_WhenTheUiTransmittingDisconnects()
    {
        using var hub = CreateHub();

        await hub.HandleMessage("""{"type":"invoke","id":"1","cmd":"radio_transmit_begin","args":{}}""", "ipad",
            CancellationToken.None);
        await hub.ClientDisconnected("desktop");
        _radio.Transmissions.ShouldBe([true]);

        await hub.ClientDisconnected("ipad");
        _radio.Transmissions.ShouldBe([true, false]);
    }

    [Fact]
    public async Task ATransmission_OnOneFrequency_GoesToTheRadio_WithTheFrequency()
    {
        using var hub = CreateHub();

        await hub.HandleMessage("""{"type":"invoke","id":"1","cmd":"radio_transmit_begin","args":{"id":"7:BIK"}}""",
            "ipad", CancellationToken.None);
        await hub.HandleMessage("""{"type":"invoke","id":"2","cmd":"radio_transmit_end","args":{}}""", "ipad",
            CancellationToken.None);
        await hub.HandleMessage("""{"type":"invoke","id":"3","cmd":"radio_transmit_begin","args":{}}""", "ipad",
            CancellationToken.None);

        _radio.Transmissions.ShouldBe([true, false, true]);
        _radio.TransmissionStations.ShouldBe(["7:BIK", null]);
    }

    [Fact]
    public async Task CallHistory_FollowsTheLines_AndClears()
    {
        _vatSys.AddLine("SDY");
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement);

        await Send(hub, """{"type":"invoke","id":"1","cmd":"coordination_call","args":{"provider":"vatsys","id":"SDY"}}""");
        _vatSys.Lines[0] = _vatSys.Lines[0] with { State = LineState.Outgoing };
        _vatSys.RaiseLinesChanged();
        _bus.Settle();
        var state = await Send(hub, """{"type":"invoke","id":"2","cmd":"state_get"}""");
        await Send(hub, """{"type":"invoke","id":"3","cmd":"calls_clear"}""");
        _bus.Settle();

        var call = state.GetProperty("data").GetProperty("calls").EnumerateArray().ShouldHaveSingleItem();
        call.GetProperty("direction").GetString().ShouldBe("outgoing");
        events.Last(e => e.GetProperty("name").GetString() == "calls:history")
            .GetProperty("payload").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task GetState_IncludesPlaybackAfkAlertsAndEffects()
    {
        using var hub = CreateHub();

        var data = (await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}""")).GetProperty("data");

        data.GetProperty("playback").GetProperty("state").GetProperty("available").GetBoolean().ShouldBeTrue();
        data.GetProperty("playback").GetProperty("recordings").GetArrayLength().ShouldBe(0);
        data.GetProperty("playback").GetProperty("settings").GetProperty("retentionMinutes").GetInt32().ShouldBe(5);
        data.GetProperty("afk").GetProperty("on").GetBoolean().ShouldBeFalse();
        data.GetProperty("afk").GetProperty("periods").GetArrayLength().ShouldBe(0);
        data.GetProperty("alerts").GetProperty("settings").GetProperty("blockedTone").GetString().ShouldBe("off");
        data.GetProperty("effects").GetProperty("duckPercent").GetInt32().ShouldBe(50);
    }

    [Fact]
    public async Task AtisMonitors_AreInTheState_AreListenedTo_AndToldToEveryUi()
    {
        _atis.Stations.AddRange([
            new AtisStation("YMML_ATIS", 118_550_000),
            new AtisStation("YSSY_ATIS", 126_250_000),
        ]);
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());
        _bus.Publish(new AtisStateChanged(_atis.Stations.ToList(), _atis.ReceiveFrequency));
        _bus.Settle();

        var state = (await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}""")).GetProperty("data");
        await Send(hub, """{"type":"invoke","id":"2","cmd":"atis_listen","args":{"callsign":"YSSY_ATIS"}}""");
        _bus.Settle();
        var received = _atis.ReceiveFrequency;
        await Send(hub, """{"type":"invoke","id":"3","cmd":"atis_stop_listening"}""");
        _bus.Settle();

        var monitor = state.GetProperty("atisMonitors").EnumerateArray().First();
        monitor.GetProperty("callsign").GetString().ShouldBe("YMML_ATIS");
        monitor.GetProperty("aerodrome").GetString().ShouldBe("YMML");
        monitor.GetProperty("isReceiving").GetBoolean().ShouldBeFalse();
        received.ShouldBe(126_250_000u);
        _atis.ReceiveFrequency.ShouldBeNull();
        var told = events.Where(e => e.GetProperty("name").GetString() == "atis:monitors")
            .Select(e => e.GetProperty("payload").EnumerateArray().Where(m => m.GetProperty("isReceiving").GetBoolean())
                .Select(m => m.GetProperty("callsign").GetString()).ToList())
            .ToList();
        told.ShouldBe([[], ["YSSY_ATIS"], []]);
    }

    [Fact]
    public async Task Afk_TurnsOnRequestBreak_AndIsToldToEveryUi()
    {
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        await Send(hub, """{"type":"invoke","id":"1","cmd":"afk_set","args":{"value":true}}""");
        var on = _requestBreak.On;
        // The UIs are told the state as it is when the bus hands the change on
        _bus.Settle();
        await Send(hub, """{"type":"invoke","id":"2","cmd":"afk_set","args":{"value":false}}""");
        _bus.Settle();

        on.ShouldBeTrue();
        _requestBreak.On.ShouldBeFalse();
        var afk = events.Where(e => e.GetProperty("name").GetString() == "afk").Select(e => e.GetProperty("payload")).ToList();
        afk.Select(a => a.GetProperty("on").GetBoolean()).ShouldBe([true, false]);
        var period = afk[1].GetProperty("periods").EnumerateArray().ShouldHaveSingleItem();
        period.GetProperty("startUtc").ValueKind.ShouldBe(JsonValueKind.String);
        period.GetProperty("endUtc").ValueKind.ShouldBe(JsonValueKind.String);
    }

    [Fact]
    public async Task SelectedPilot_IsInTheState_AndFollowed()
    {
        _selectedPilot.Select(new SelectedPilot("QFA1", "Jo Bloggs"));
        using var hub = CreateHub();
        var events = new List<JsonElement>();
        hub.Broadcast += message => events.Add(JsonDocument.Parse(message).RootElement.Clone());

        var state = await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}""");
        _selectedPilot.Select(null);
        _bus.Settle();

        state.GetProperty("data").GetProperty("selectedPilot").GetProperty("callsign").GetString().ShouldBe("QFA1");
        var changed = events.ShouldHaveSingleItem();
        changed.GetProperty("name").GetString().ShouldBe("radar:selected_pilot");
        changed.GetProperty("payload").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Settings_AreBroughtIntoRange_ByFeature()
    {
        using var hub = CreateHub();

        var playback = await Send(hub, """{"type":"invoke","id":"1","cmd":"playback_set_settings","args":{"settings":{"retentionMinutes":9}}}""");
        var alerts = await Send(hub, """{"type":"invoke","id":"2","cmd":"alerts_set_settings","args":{"settings":{"handoffRepeatSeconds":60,"blockedTone":"after"}}}""");
        var effects = await Send(hub, """{"type":"invoke","id":"3","cmd":"audio_set_effects","args":{"settings":{"duckPercent":47}}}""");

        playback.GetProperty("data").GetProperty("retentionMinutes").GetInt32().ShouldBe(5);
        alerts.GetProperty("data").GetProperty("handoffRepeatSeconds").GetInt32().ShouldBe(10);
        alerts.GetProperty("data").GetProperty("blockedTone").GetString().ShouldBe("after");
        effects.GetProperty("data").GetProperty("duckPercent").GetInt32().ShouldBe(50);
    }

    [Fact]
    public async Task PlayingARecordingNoLongerKept_Fails()
    {
        using var hub = CreateHub();

        var reply = await Send(hub, """{"type":"invoke","id":"1","cmd":"playback_play","args":{"id":42,"continuous":false}}""");

        reply.GetProperty("ok").GetBoolean().ShouldBeFalse();
        reply.GetProperty("error").GetString().ShouldBe("That recording is no longer kept");
    }

    [Fact]
    public async Task Recordings_ListTheirParticipants_ByKind()
    {
        using var hub = CreateHub();
        var start = new DateTime(2026, 12, 21, 4, 0, 0, DateTimeKind.Utc);
        _bus.Publish(new RecordingCaptured(new CapturedRecording(start, start.AddSeconds(2), 118_500_000, null,
            [new FrequencyParticipant("ML-ELW_CTR", "ELW", 118_500_000), new FrequencyParticipant("ML-ELW_CTR", "ELW", 124_200_000)],
            Blocked: false, BlockedWhileTransmitting: false, IsOwn: true, IsSilent: false, [], 0, 0)));
        _bus.Publish(new RecordingCaptured(new CapturedRecording(start.AddSeconds(5), start.AddSeconds(9), 0, "Hotline",
            [new CallParticipant("SAN")], Blocked: false, BlockedWhileTransmitting: false, IsOwn: false, IsSilent: true, [], 0, 0)));
        _bus.Settle();

        var recordings = (await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}"""))
            .GetProperty("data").GetProperty("playback").GetProperty("recordings").EnumerateArray().ToList();

        recordings.Count.ShouldBe(2);
        recordings[0].GetProperty("participants").GetRawText()
            .ShouldBe("""[{"kind":"call","positionId":"SAN"}]""");
        recordings[1].GetProperty("participants").GetRawText().ShouldBe(
            """[{"kind":"frequency","callsign":"ML-ELW_CTR","positionId":"ELW","frequencyHz":118500000},"""
            + """{"kind":"frequency","callsign":"ML-ELW_CTR","positionId":"ELW","frequencyHz":124200000}]""");
        recordings[1].TryGetProperty("frequencyHz", out _).ShouldBeFalse();
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Blocked_IsForgotten_OnADisconnect(bool network)
    {
        using var hub = CreateHub();
        _radio.Transmitting = true;
        _radio.RaiseTransmittingChanged();
        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        _bus.Settle();

        if (network)
        {
            _bus.Publish(new NetworkDisconnected());
        }
        else
        {
            _bus.Publish(new AfvDisconnected());
        }

        _bus.Settle();

        (await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}"""))
            .GetProperty("data").GetProperty("alerts").GetProperty("blocked").GetProperty("transmission")
            .ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Playback_IsUnavailable_WhenNothingCanBeCaptured()
    {
        using var hub = CreateHub();

        _bus.Publish(new CaptureUnavailable("the Say Again plugin is installed"));
        _bus.Settle();

        var state = (await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}"""))
            .GetProperty("data").GetProperty("playback").GetProperty("state");
        state.GetProperty("available").GetBoolean().ShouldBeFalse();
        state.GetProperty("disabledReason").GetString().ShouldBe("the Say Again plugin is installed");
    }
    [Fact]
    public async Task Blocked_ComesFromTheBus_AndShowsUntilSixSecondsAfterLettingGo()
    {
        using var hub = CreateHub();
        _radio.Transmitting = true;
        _radio.RaiseTransmittingChanged();

        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        _bus.Settle();
        var whileTransmitting = await Blocked(hub);
        _radio.Transmitting = false;
        _radio.RaiseTransmittingChanged();
        _bus.Settle();
        _time.Advance(TimeSpan.FromSeconds(5));
        var afterLettingGo = await Blocked(hub);
        _time.Advance(TimeSpan.FromSeconds(2));
        var later = await Blocked(hub);

        whileTransmitting.GetProperty("callsign").GetString().ShouldBe("QFA1");
        whileTransmitting.GetProperty("where").GetString().ShouldBe("118.500");
        afterLettingGo.ValueKind.ShouldBe(JsonValueKind.Object);
        later.ValueKind.ShouldBe(JsonValueKind.Null);

        static async Task<JsonElement> Blocked(RemoteHub hub) =>
            (await Send(hub, """{"type":"invoke","id":"1","cmd":"state_get"}"""))
            .GetProperty("data").GetProperty("alerts").GetProperty("blocked").GetProperty("transmission");
    }

    [Theory]
    [InlineData("playback_play_latest")]
    [InlineData("playback_pause")]
    [InlineData("playback_resume")]
    [InlineData("playback_stop")]
    public async Task PlaybackCommands_DoNothing_WithNothingToPlay(string command)
    {
        using var hub = CreateHub();

        var reply = await Send(hub, $$"""{"type":"invoke","id":"1","cmd":"{{command}}"}""");
        var state = await Send(hub, """{"type":"invoke","id":"2","cmd":"state_get"}""");

        reply.GetProperty("ok").GetBoolean().ShouldBeTrue();
        state.GetProperty("data").GetProperty("playback").GetProperty("state").GetProperty("playing").ValueKind
            .ShouldBe(JsonValueKind.Null);
    }

    [Theory]
    [InlineData(BlockedTone.During, true, true)]
    [InlineData(BlockedTone.After, false, true)]
    [InlineData(BlockedTone.Off, false, false)]
    public async Task BlockedTone_PlaysAtItsTime(BlockedTone tone, bool whileTransmitting, bool atRelease)
    {
        var output = new FakeAlertOutput();
        using var alerts = new AlertService(new FakeSettingsProvider<AlertSettings>(new() { BlockedTone = tone }), output,
            _bus, _time, NullLogger<AlertService>.Instance);
        _radio.Transmitting = true;
        _radio.RaiseTransmittingChanged();

        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        _bus.Settle();
        await Task.Delay(100);
        var during = output.Played.Count;
        _radio.Transmitting = false;
        _radio.RaiseTransmittingChanged();
        await Task.Delay(100);

        during.ShouldBe(whileTransmitting ? 1 : 0);
        output.Played.Count.ShouldBe(atRelease ? 1 : 0);
        alerts.GetBlocked().Transmission.ShouldBe(new BlockedTransmission("QFA1", "118.500"));
    }

    [Fact]
    public async Task TheFirstStationToBlockATransmission_IsReported_OnceATransmission()
    {
        var output = new FakeAlertOutput();
        using var alerts = new AlertService(new FakeSettingsProvider<AlertSettings>(new() { BlockedTone = BlockedTone.During }),
            output, _bus, _time, NullLogger<AlertService>.Instance);
        _radio.Transmitting = true;
        _radio.RaiseTransmittingChanged();

        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        _bus.Publish(new BlockingStarted(124_200_000, "VOZ2"));
        _bus.Settle();
        var reported = alerts.GetBlocked().Transmission;
        _radio.Transmitting = false;
        _radio.RaiseTransmittingChanged();
        _radio.Transmitting = true;
        _radio.RaiseTransmittingChanged();
        _bus.Publish(new BlockingStarted(124_200_000, "VOZ2"));
        _bus.Settle();
        await Task.Delay(100);

        reported.ShouldBe(new BlockedTransmission("QFA1", "118.500"));
        alerts.GetBlocked().Transmission.ShouldBe(new BlockedTransmission("VOZ2", "124.200"));
        output.Played.Count.ShouldBe(2);
    }

    [Fact]
    public void TheFrequenciesBlocked_AreThoseAReceiverStillHearsBlocking()
    {
        using var alerts = new AlertService(new FakeSettingsProvider<AlertSettings>(), new FakeAlertOutput(), _bus,
            _time, NullLogger<AlertService>.Instance);

        _bus.Publish(new BlockingStarted(124_200_000, "VOZ2"));
        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        _bus.Publish(new BlockingEnded(118_500_000));
        _bus.Settle();
        var oneReceiverLeft = alerts.GetBlocked().Frequencies;
        _bus.Publish(new BlockingEnded(118_500_000));
        _bus.Publish(new BlockingEnded(124_200_000));
        _bus.Settle();

        oneReceiverLeft.ShouldBe([118_500_000u, 124_200_000u]);
        alerts.GetBlocked().Frequencies.ShouldBeEmpty();
    }

    [Fact]
    public void Blocked_IsReported_EvenWhenTheUiDoesNotDisplayIt()
    {
        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        using var alerts = new AlertService(
            new FakeSettingsProvider<AlertSettings>(new() { ShowBlocked = false }),
            new FakeAlertOutput(),
            _bus,
            _time,
            NullLogger<AlertService>.Instance);

        _bus.Publish(new BlockingStarted(118_500_000, "QFA1"));
        _bus.Settle();

        alerts.GetBlocked().Frequencies.ShouldBe([118_500_000u]);
    }
}
