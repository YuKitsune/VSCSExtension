using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Atis.Messages;

namespace VSCSExtension.Tests;

public class AtisMonitorServiceTests : IDisposable
{
    static readonly AtisStation Melbourne = new("YMML_ATIS", 118_550_000, -37.67, 144.84);
    static readonly AtisStation Essendon = new("YMEN_ATIS", 119_800_000, -37.73, 144.90);
    static readonly AtisStation Sydney = new("YSSY_ATIS", 126_250_000, -33.95, 151.18);

    readonly FakeAtisProvider _atis = new();
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 4, 0, 0, TimeSpan.Zero));
    readonly ImmediateMessageBus _bus = new();
    readonly AtisMonitorService _service;
    readonly List<AtisMonitorsChanged> _published = [];

    public AtisMonitorServiceTests()
    {
        _service = new AtisMonitorService(_atis, _bus, _time, NullLogger<AtisMonitorService>.Instance);
        _bus.Subscribe<AtisMonitorsChanged>(_published.Add);
    }

    public void Dispose() => _service.Dispose();

    void Start()
    {
        _service.Start();
        Tick();
    }

    void Tick() => _time.Advance(TimeSpan.FromMilliseconds(250));

    AtisMonitor MonitorFor(AtisStation station) =>
        _service.GetMonitors().Single(m => m.Callsign == station.Callsign);

    [Fact]
    public void EachAtisOnTheAir_HasAButton_InTheProvidersOrder()
    {
        _atis.Stations.AddRange([Melbourne, Essendon, Sydney]);

        Start();

        var monitors = _service.GetMonitors();
        monitors.Select(m => m.Callsign).ShouldBe(["YMML_ATIS", "YMEN_ATIS", "YSSY_ATIS"]);
        monitors.ShouldAllBe(m => !m.Receive);
        _published.ShouldHaveSingleItem().Monitors.ShouldBe(monitors);
    }

    [Fact]
    public void AButton_IsLabelledWithTheAerodrome()
    {
        _atis.Stations.Add(Melbourne);

        Start();

        MonitorFor(Melbourne).Aerodrome.ShouldBe("YMML");
    }

    [Fact]
    public void NoAtisOnTheAir_NoButtons()
    {
        Start();

        _service.GetMonitors().ShouldBeEmpty();
    }

    [Fact]
    public async Task Listen_ListensToTheAtis()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();

        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBe(Sydney.Frequency);
        _atis.Log.ShouldBe(["listen YSSY_ATIS"]);
        MonitorFor(Sydney).Receive.ShouldBeTrue();
        MonitorFor(Melbourne).Receive.ShouldBeFalse();
    }

    [Fact]
    public async Task ListeningToAnother_MovesTheMonitor_SoOnlyOneIsReceived()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        await _service.Listen("YMML_ATIS", CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBe(Melbourne.Frequency);
        MonitorFor(Melbourne).Receive.ShouldBeTrue();
        MonitorFor(Sydney).Receive.ShouldBeFalse();
    }

    [Fact]
    public async Task StopListening_StopsTheAtisReceived()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        await _service.StopListening(CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
        _service.GetMonitors().ShouldAllBe(m => !m.Receive);
    }

    [Fact]
    public async Task ListeningToAnAtisNoLongerOnTheAir_IsIgnored()
    {
        _atis.Stations.Add(Sydney);
        Start();

        await _service.Listen("YBBN_ATIS", CancellationToken.None);

        _atis.Log.ShouldBeEmpty();
        _atis.ReceiveFrequency.ShouldBeNull();
    }

    [Fact]
    public async Task TheAtisChosen_IsTakenBack_WhenSomethingElseTakesTheMonitor()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        // vatSys points the monitor back at the controller's first ATIS when it uploads a new letter
        _atis.ReceiveFrequency = Melbourne.Frequency;
        Tick();

        _atis.ReceiveFrequency.ShouldBe(Sydney.Frequency);
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "listen YSSY_ATIS"]);
        MonitorFor(Sydney).Receive.ShouldBeTrue();
    }

    [Fact]
    public async Task TheAtisChosen_IsTakenBack_WhenTheMonitorIsCleared()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        // vatSys clears the monitor when the controller's first ATIS stops
        _atis.ReceiveFrequency = null;
        Tick();

        _atis.ReceiveFrequency.ShouldBe(Sydney.Frequency);
    }

    [Fact]
    public async Task WhenTheAtisChosenGoesOffTheAir_ListeningStops_AndItsButtonGoes()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        _atis.Stations.Remove(Sydney);
        Tick();

        _atis.ReceiveFrequency.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
        _service.GetMonitors().Select(m => m.Callsign).ShouldBe(["YMML_ATIS"]);
        _service.GetMonitors().ShouldAllBe(m => !m.Receive);

        // And it does not come back on its own
        _atis.Stations.Add(Sydney);
        Tick();
        _atis.ReceiveFrequency.ShouldBeNull();
    }

    [Fact]
    public void UntilAnAtisIsChosen_TheMonitorIsLeftAlone()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        Tick();
        Tick();

        _atis.Log.ShouldBeEmpty();
    }

    [Fact]
    public void AnAtisReceivedThroughTheMonitorTurnedOnElsewhere_ShowsAsReceived()
    {
        // vatSys's own Monitor ATIS key, on the controller's first ATIS
        _atis.Stations.AddRange([Melbourne, Sydney]);
        _atis.ReceiveFrequency = Melbourne.Frequency;

        Start();

        MonitorFor(Melbourne).Receive.ShouldBeTrue();
        _atis.Log.ShouldBeEmpty();
    }

    [Fact]
    public async Task StoppingTheAtisReceivedThroughTheMonitorTurnedOnElsewhere_StopsIt()
    {
        _atis.Stations.Add(Melbourne);
        _atis.ReceiveFrequency = Melbourne.Frequency;
        Start();

        await _service.StopListening(CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBeNull();
    }

    [Fact]
    public async Task AtisMonitorsChanged_IsPublishedOnlyWhenTheMonitorsChange()
    {
        _atis.Stations.Add(Sydney);
        Start();
        _published.Count.ShouldBe(1);

        Tick();
        Tick();
        _published.Count.ShouldBe(1);

        await _service.Listen("YSSY_ATIS", CancellationToken.None);
        _published.Count.ShouldBe(2);

        // Another ATIS on the air adds a button
        _atis.Stations.Add(Melbourne);
        Tick();
        _published.Count.ShouldBe(3);
    }

    [Fact]
    public void WhenFollowingTheAtisesFails_TheButtonsGo_AndItStopsTrying()
    {
        _atis.Stations.Add(Sydney);
        Start();

        _atis.Fail = true;
        Tick();
        _service.GetMonitors().ShouldBeEmpty();

        _atis.Fail = false;
        var reads = _atis.Reads;
        Tick();
        Tick();
        _atis.Reads.ShouldBe(reads);
        _service.GetMonitors().ShouldBeEmpty();
    }

    [Fact]
    public async Task Disposing_StopsListeningToTheAtisChosen()
    {
        _atis.Stations.Add(Sydney);
        Start();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        _service.Dispose();

        _atis.ReceiveFrequency.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
    }

    [Fact]
    public void Disposing_WithNoAtisChosen_LeavesTheMonitorAlone()
    {
        _atis.Stations.Add(Melbourne);
        _atis.ReceiveFrequency = Melbourne.Frequency;
        Start();

        _service.Dispose();

        _atis.ReceiveFrequency.ShouldBe(Melbourne.Frequency);
        _atis.Log.ShouldBeEmpty();
    }
}

public class AtisFrequenciesTests
{
    [Theory]
    [InlineData(18100, 118_100_000u)]
    [InlineData(18025, 118_025_000u)]
    [InlineData(26975, 126_975_000u)]
    [InlineData(12600, 112_600_000u)] // on a VOR
    public void ANetworkFrequency_IsInHz(int network, uint hz)
    {
        AtisFrequencies.FromNetwork(network).ShouldBe(hz);
    }

    [Theory]
    [InlineData(18020, 118_025_000u)]
    [InlineData(32070, 132_075_000u)]
    public void An833ChannelName_IsTheFrequency5KhzAbove(int network, uint hz)
    {
        AtisFrequencies.FromNetwork(network).ShouldBe(hz);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99998)]
    [InlineData(7975)]
    [InlineData(37000)]
    public void AFrequencyOutsideTheAirBand_IsNone(int network)
    {
        AtisFrequencies.FromNetwork(network).ShouldBeNull();
    }
}
