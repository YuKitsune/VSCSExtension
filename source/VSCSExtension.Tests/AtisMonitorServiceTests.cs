using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Atis.Messages;

namespace VSCSExtension.Tests;

public class AtisMonitorServiceTests : IDisposable
{
    static readonly AtisStation Melbourne = new("YMML_ATIS", 118_550_000);
    static readonly AtisStation Essendon = new("YMEN_ATIS", 119_800_000);
    static readonly AtisStation Sydney = new("YSSY_ATIS", 126_250_000);

    readonly FakeAtisProvider _atis = new();
    readonly ImmediateMessageBus _bus = new();
    readonly AtisMonitorService _service;
    readonly List<AtisMonitorsChanged> _published = [];

    public AtisMonitorServiceTests()
    {
        _service = new AtisMonitorService(_atis, _bus, NullLogger<AtisMonitorService>.Instance);
        _bus.Subscribe<AtisMonitorsChanged>(_published.Add);
    }

    public void Dispose() => _service.Dispose();

    // The provider says what the ATISes and the monitor are now
    void Changed() => _bus.Publish(new AtisStateChanged(_atis.Stations.ToList(), _atis.ReceiveFrequency));

    AtisMonitor MonitorFor(AtisStation station) =>
        _service.GetMonitors().Single(m => m.Callsign == station.Callsign);

    [Fact]
    public void EachAtisOnTheAir_IsListed_InTheProvidersOrder()
    {
        _atis.Stations.AddRange([Melbourne, Essendon, Sydney]);

        Changed();

        var monitors = _service.GetMonitors();
        monitors.Select(m => m.Callsign).ShouldBe(["YMML_ATIS", "YMEN_ATIS", "YSSY_ATIS"]);
        monitors.ShouldAllBe(m => !m.IsReceiving);
        _published.ShouldHaveSingleItem().Monitors.ShouldBe(monitors);
    }

    [Fact]
    public void AnAtis_HasItsAerodrome()
    {
        _atis.Stations.Add(Melbourne);

        Changed();

        MonitorFor(Melbourne).Aerodrome.ShouldBe("YMML");
    }

    [Fact]
    public void NoAtisOnTheAir_NoneListed()
    {
        Changed();

        _service.GetMonitors().ShouldBeEmpty();
    }

    [Fact]
    public async Task Listen_ListensToTheAtis()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();

        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBe(Sydney.Frequency);
        _atis.Log.ShouldBe(["listen YSSY_ATIS"]);
        MonitorFor(Sydney).IsReceiving.ShouldBeTrue();
        MonitorFor(Melbourne).IsReceiving.ShouldBeFalse();
    }

    [Fact]
    public async Task ListeningToAnother_MovesTheMonitor_SoOnlyOneIsReceived()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        await _service.Listen("YMML_ATIS", CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBe(Melbourne.Frequency);
        MonitorFor(Melbourne).IsReceiving.ShouldBeTrue();
        MonitorFor(Sydney).IsReceiving.ShouldBeFalse();
    }

    [Fact]
    public async Task StopListening_StopsTheAtisReceived()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        await _service.StopListening(CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
        _service.GetMonitors().ShouldAllBe(m => !m.IsReceiving);
    }

    [Fact]
    public async Task ListeningToAnAtisNoLongerOnTheAir_IsIgnored()
    {
        _atis.Stations.Add(Sydney);
        Changed();

        await _service.Listen("YBBN_ATIS", CancellationToken.None);

        _atis.Log.ShouldBeEmpty();
        _atis.ReceiveFrequency.ShouldBeNull();
    }

    [Fact]
    public async Task TheAtisChosen_IsTakenBack_WhenSomethingElseTakesTheMonitor()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        // vatSys points the monitor back at the controller's first ATIS when it uploads a new letter
        _atis.ReceiveFrequency = Melbourne.Frequency;
        Changed();

        _atis.ReceiveFrequency.ShouldBe(Sydney.Frequency);
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "listen YSSY_ATIS"]);
        MonitorFor(Sydney).IsReceiving.ShouldBeTrue();
    }

    [Fact]
    public async Task TheAtisChosen_IsTakenBack_WhenTheMonitorIsCleared()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        // vatSys clears the monitor when the controller's first ATIS stops
        _atis.ReceiveFrequency = null;
        Changed();

        _atis.ReceiveFrequency.ShouldBe(Sydney.Frequency);
    }

    [Fact]
    public async Task WhenTheAtisChosenGoesOffTheAir_ListeningStops_AndItGoesFromTheList()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        _atis.Stations.Remove(Sydney);
        Changed();

        _atis.ReceiveFrequency.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
        _service.GetMonitors().Select(m => m.Callsign).ShouldBe(["YMML_ATIS"]);
        _service.GetMonitors().ShouldAllBe(m => !m.IsReceiving);

        // And it does not come back on its own
        _atis.Stations.Add(Sydney);
        Changed();
        _atis.ReceiveFrequency.ShouldBeNull();
    }

    [Fact]
    public void UntilAnAtisIsChosen_TheMonitorIsLeftAlone()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();
        Changed();
        Changed();

        _atis.Log.ShouldBeEmpty();
    }

    [Fact]
    public void AnAtisReceivedThroughTheMonitorTurnedOnElsewhere_ShowsAsReceived()
    {
        // vatSys's own Monitor ATIS key, on the controller's first ATIS
        _atis.Stations.AddRange([Melbourne, Sydney]);
        _atis.ReceiveFrequency = Melbourne.Frequency;

        Changed();

        MonitorFor(Melbourne).IsReceiving.ShouldBeTrue();
        _atis.Log.ShouldBeEmpty();
    }

    [Fact]
    public async Task StoppingTheAtisReceivedThroughTheMonitorTurnedOnElsewhere_StopsIt()
    {
        _atis.Stations.Add(Melbourne);
        _atis.ReceiveFrequency = Melbourne.Frequency;
        Changed();

        await _service.StopListening(CancellationToken.None);

        _atis.ReceiveFrequency.ShouldBeNull();
    }

    [Fact]
    public async Task AtisMonitorsChanged_IsPublishedOnlyWhenTheMonitorsChange()
    {
        _atis.Stations.Add(Sydney);
        Changed();
        _published.Count.ShouldBe(1);

        Changed();
        Changed();
        _published.Count.ShouldBe(1);

        await _service.Listen("YSSY_ATIS", CancellationToken.None);
        _published.Count.ShouldBe(2);

        // Another ATIS on the air adds it to the list
        _atis.Stations.Add(Melbourne);
        Changed();
        _published.Count.ShouldBe(3);
    }

    [Fact]
    public async Task WhenTakingTheMonitorBackFails_ItKeepsFollowing()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Changed();
        await _service.Listen("YSSY_ATIS", CancellationToken.None);

        _atis.Failing = true;
        _atis.ReceiveFrequency = Melbourne.Frequency;
        Changed();
        MonitorFor(Melbourne).IsReceiving.ShouldBeTrue();

        _atis.Failing = false;
        Changed();
        _atis.ReceiveFrequency.ShouldBe(Sydney.Frequency);
        MonitorFor(Sydney).IsReceiving.ShouldBeTrue();
    }

    [Fact]
    public async Task Disposing_StopsListeningToTheAtisChosen()
    {
        _atis.Stations.Add(Sydney);
        Changed();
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
        Changed();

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
