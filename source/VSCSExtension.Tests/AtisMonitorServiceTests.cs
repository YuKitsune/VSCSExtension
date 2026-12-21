using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Atis;
using VSCSExtension.Core.Coordination;

namespace VSCSExtension.Tests;

public class AtisMonitorServiceTests : IDisposable
{
    static readonly AtisStation Melbourne = new("YMML_ATIS", 118_550_000, -37.67, 144.84, Own: true, 'K');
    static readonly AtisStation Essendon = new("YMEN_ATIS", 119_800_000, -37.73, 144.90, Own: true, 'B');
    static readonly AtisStation Sydney = new("YSSY_ATIS", 126_250_000, -33.95, 151.18, Own: false);

    readonly FakeAtisProvider _atis = new();
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 4, 0, 0, TimeSpan.Zero));
    readonly AtisMonitorService _service;
    int _changes;

    public AtisMonitorServiceTests()
    {
        _service = new AtisMonitorService(_atis, _time, NullLogger<AtisMonitorService>.Instance);
        _service.LinesChanged += (_, _) => _changes++;
    }

    public void Dispose() => _service.Dispose();

    void Start()
    {
        _service.Start();
        Tick();
    }

    void Tick() => _time.Advance(TimeSpan.FromMilliseconds(250));

    CoordinationLine LineFor(AtisStation station) =>
        _service.GetLines().Single(l => l.Key.Id == station.Callsign);

    [Fact]
    public void EachAtisOnTheAir_HasAKey_InTheProvidersOrder()
    {
        _atis.Stations.AddRange([Melbourne, Essendon, Sydney]);

        Start();

        var lines = _service.GetLines();
        lines.Select(l => l.Key).ShouldBe([
            new LineKey("atis", "YMML_ATIS"),
            new LineKey("atis", "YMEN_ATIS"),
            new LineKey("atis", "YSSY_ATIS"),
        ]);
        lines.ShouldAllBe(l => l.Type == LineType.AtisMonitor && l.Facility == Facility.Atis && l.Available);
        lines.ShouldAllBe(l => l.State == LineState.Idle);
    }

    [Fact]
    public void TheControllersOwnAtis_IsMarkedOwn_AndShowsItsLetter()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);

        Start();

        var own = LineFor(Melbourne);
        own.Own.ShouldBeTrue();
        own.Label.ShouldBe(["YMML", "K"]);
        own.Callsign.ShouldBe("YMML_ATIS");

        var other = LineFor(Sydney);
        other.Own.ShouldBeFalse();
        other.Label.ShouldBe(["YSSY"]);
    }

    [Fact]
    public void NoAtisOnTheAir_NoKeys()
    {
        Start();

        _service.GetLines().ShouldBeEmpty();
    }

    [Fact]
    public async Task Pressing_ListensToTheAtis()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();

        await _service.Call("YSSY_ATIS", CancellationToken.None);

        _atis.Heard.ShouldBe(Sydney.Frequency);
        _atis.Log.ShouldBe(["listen YSSY_ATIS"]);
        LineFor(Sydney).State.ShouldBe(LineState.Connected);
        LineFor(Melbourne).State.ShouldBe(LineState.Idle);
    }

    [Fact]
    public async Task PressingAnother_MovesTheMonitor_SoOnlyOneIsHeard()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Call("YSSY_ATIS", CancellationToken.None);

        await _service.Call("YMML_ATIS", CancellationToken.None);

        _atis.Heard.ShouldBe(Melbourne.Frequency);
        LineFor(Melbourne).State.ShouldBe(LineState.Connected);
        LineFor(Sydney).State.ShouldBe(LineState.Idle);
    }

    [Fact]
    public async Task PressingTheOneHeard_StopsListening()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Call("YSSY_ATIS", CancellationToken.None);

        await _service.HangUp("YSSY_ATIS", CancellationToken.None);

        _atis.Heard.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
        _service.GetLines().ShouldAllBe(l => l.State == LineState.Idle);
    }

    [Fact]
    public async Task PressingAnAtisNoLongerOnTheAir_IsIgnored()
    {
        _atis.Stations.Add(Sydney);
        Start();

        await _service.Call("YBBN_ATIS", CancellationToken.None);

        _atis.Log.ShouldBeEmpty();
        _atis.Heard.ShouldBeNull();
    }

    [Fact]
    public async Task TheAtisChosen_IsTakenBack_WhenSomethingElseTakesTheMonitor()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Call("YSSY_ATIS", CancellationToken.None);

        // vatSys points the monitor back at the controller's first ATIS when it uploads a new letter
        _atis.Heard = Melbourne.Frequency;
        Tick();

        _atis.Heard.ShouldBe(Sydney.Frequency);
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "listen YSSY_ATIS"]);
        LineFor(Sydney).State.ShouldBe(LineState.Connected);
    }

    [Fact]
    public async Task TheAtisChosen_IsTakenBack_WhenTheMonitorIsCleared()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Call("YSSY_ATIS", CancellationToken.None);

        // vatSys clears the monitor when the controller's first ATIS stops
        _atis.Heard = null;
        Tick();

        _atis.Heard.ShouldBe(Sydney.Frequency);
    }

    [Fact]
    public async Task WhenTheAtisChosenGoesOffTheAir_ListeningStops_AndItsKeyGoes()
    {
        _atis.Stations.AddRange([Melbourne, Sydney]);
        Start();
        await _service.Call("YSSY_ATIS", CancellationToken.None);

        _atis.Stations.Remove(Sydney);
        Tick();

        _atis.Heard.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
        _service.GetLines().Select(l => l.Key.Id).ShouldBe(["YMML_ATIS"]);
        _service.GetLines().ShouldAllBe(l => l.State == LineState.Idle);

        // And it does not come back on its own
        _atis.Stations.Add(Sydney);
        Tick();
        _atis.Heard.ShouldBeNull();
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
    public void AnAtisHeardThroughTheMonitorTurnedOnElsewhere_ShowsAsHeard()
    {
        // vatSys's own Monitor ATIS key, on the controller's first ATIS
        _atis.Stations.AddRange([Melbourne, Sydney]);
        _atis.Heard = Melbourne.Frequency;

        Start();

        LineFor(Melbourne).State.ShouldBe(LineState.Connected);
        _atis.Log.ShouldBeEmpty();
    }

    [Fact]
    public async Task StoppingTheAtisHeardThroughTheMonitorTurnedOnElsewhere_StopsIt()
    {
        _atis.Stations.Add(Melbourne);
        _atis.Heard = Melbourne.Frequency;
        Start();

        await _service.HangUp("YMML_ATIS", CancellationToken.None);

        _atis.Heard.ShouldBeNull();
    }

    [Fact]
    public async Task LinesChanged_IsRaisedOnlyWhenTheKeysChange()
    {
        _atis.Stations.Add(Sydney);
        Start();
        _changes.ShouldBe(1);

        Tick();
        Tick();
        _changes.ShouldBe(1);

        await _service.Call("YSSY_ATIS", CancellationToken.None);
        _changes.ShouldBe(2);

        // A new letter changes the key
        _atis.Stations[0] = Sydney with { Letter = 'C' };
        Tick();
        _changes.ShouldBe(3);
    }

    [Fact]
    public void WhenFollowingTheAtisesFails_TheKeysGo_AndItStopsTrying()
    {
        _atis.Stations.Add(Sydney);
        Start();

        _atis.Fail = true;
        Tick();
        _service.GetLines().ShouldBeEmpty();

        _atis.Fail = false;
        var reads = _atis.Reads;
        Tick();
        Tick();
        _atis.Reads.ShouldBe(reads);
        _service.GetLines().ShouldBeEmpty();
    }

    [Fact]
    public async Task Disposing_StopsListeningToTheAtisChosen()
    {
        _atis.Stations.Add(Sydney);
        Start();
        await _service.Call("YSSY_ATIS", CancellationToken.None);

        _service.Dispose();

        _atis.Heard.ShouldBeNull();
        _atis.Log.ShouldBe(["listen YSSY_ATIS", "stop"]);
    }

    [Fact]
    public void Disposing_WithNoAtisChosen_LeavesTheMonitorAlone()
    {
        _atis.Stations.Add(Melbourne);
        _atis.Heard = Melbourne.Frequency;
        Start();

        _service.Dispose();

        _atis.Heard.ShouldBe(Melbourne.Frequency);
        _atis.Log.ShouldBeEmpty();
    }

    [Fact]
    public async Task Answer_DoesNothing()
    {
        _atis.Stations.Add(Sydney);
        Start();

        await _service.Answer("YSSY_ATIS", CancellationToken.None);

        _atis.Log.ShouldBeEmpty();
    }

    sealed class FakeAtisProvider : IAtisProvider
    {
        public List<AtisStation> Stations { get; } = [];
        public uint? Heard { get; set; }
        public List<string> Log { get; } = [];
        public bool Fail { get; set; }
        public int Reads { get; private set; }

        public Task<AtisState> GetState(CancellationToken cancellationToken)
        {
            Reads++;
            return Fail
                ? Task.FromException<AtisState>(new InvalidOperationException("vatSys changed"))
                : Task.FromResult(new AtisState(Stations.ToList(), Heard));
        }

        public Task Listen(AtisStation station, CancellationToken cancellationToken)
        {
            Log.Add($"listen {station.Callsign}");
            Heard = station.Frequency;
            return Task.CompletedTask;
        }

        public Task StopListening(CancellationToken cancellationToken)
        {
            Log.Add("stop");
            Heard = null;
            return Task.CompletedTask;
        }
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
