using Shouldly;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Tests;

public class DirectAccessLayoutTests
{
    readonly FakeCoordinationProvider _vatSys = new("vatsys");

    [Fact]
    public void VatSysLayout_PutsAllTheLinesOnOneCoordTab()
    {
        _vatSys.AddLine("hot", type: LineType.Hotline);
        _vatSys.AddLine("cold", type: LineType.Coldline);
        _vatSys.AddLine("mon", type: LineType.MonitorIn);
        using var service = new CoordinationService([_vatSys], new ImmediateMessageBus());

        var tabs = service.GetTabs();

        tabs.Select(t => t.Label).ShouldBe(["COORD"]);
        tabs[0].Keys.Select(k => (k.Line.Id, k.Row, k.Column)).ShouldBe([("hot", 0, 0), ("cold", 1, 0), ("mon", 2, 0)]);
    }

    [Fact]
    public void VatSysPages_LeaveOutAPageWithoutLines()
    {
        _vatSys.AddLine("cold");
        using var service = new CoordinationService([_vatSys], new ImmediateMessageBus());

        service.GetTabs().Select(t => t.Label).ShouldBe(["COORD"]);
    }

    [Fact]
    public void Place_KeepsFixedPositions_AndFillsTheGapsDownEachColumn()
    {
        var lines = Lines("a", "b", "c");
        var tab = new DirectAccessTab("t", "T", 2, 2, [
            new DirectAccessKey(Key("a"), 0, 0),
            new DirectAccessKey(Key("b")),
            new DirectAccessKey(Key("c"), 0, 1),
        ]);

        var placed = DirectAccessPlacement.Place([tab], lines).ShouldHaveSingleItem();

        placed.Keys.Select(k => (k.Line.Id, k.Row, k.Column)).ShouldBe([("a", 0, 0), ("c", 0, 1), ("b", 1, 0)]);
    }

    [Fact]
    public void Place_LeavesOutKeysForMissingLines_OutsideTheGrid_OrOnATakenCell()
    {
        var lines = Lines("a", "b", "c");
        var tab = new DirectAccessTab("t", "T", 2, 2, [
            new DirectAccessKey(Key("a"), 0, 0),
            new DirectAccessKey(Key("b"), 0, 0),
            new DirectAccessKey(Key("c"), 5, 0),
            new DirectAccessKey(Key("gone")),
        ]);

        var placed = DirectAccessPlacement.Place([tab], lines).ShouldHaveSingleItem();

        placed.Keys.Select(k => k.Line.Id).ShouldBe(["a"]);
    }

    [Fact]
    public void Place_ContinuesOnMoreTabs_WhenTheGridIsFull()
    {
        var lines = Lines("a", "b", "c", "d", "e");
        var tab = new DirectAccessTab("coord", "COORD", 2, 1, lines.Select(l => new DirectAccessKey(l.Key)).ToList());

        var placed = DirectAccessPlacement.Place([tab], lines);

        placed.Select(t => (t.Id, t.Label, t.Keys.Count)).ShouldBe([
            ("coord", "COORD", 2),
            ("coord-2", "COORD 2", 2),
            ("coord-3", "COORD 3", 1),
        ]);
        placed[1].Keys.Select(k => (k.Line.Id, k.Row, k.Column)).ShouldBe([("c", 0, 0), ("d", 1, 0)]);
    }

    static LineKey Key(string id) => new("vatsys", id);

    static IReadOnlyList<CoordinationLine> Lines(params string[] ids) =>
        ids.Select(id => new CoordinationLine(Key(id), [id], id, LineType.Coldline, LineState.Idle, true)).ToList();

    [Theory]
    [InlineData("BN-SS_CTR", Facility.Enroute)]
    [InlineData("ML_FSS", Facility.Enroute)]
    [InlineData("SY-N_APP", Facility.Terminal)]
    [InlineData("SY_DEP", Facility.Terminal)]
    [InlineData("ML-FMP", Facility.Terminal)]
    [InlineData("BN_TWR", Facility.Aerodrome)]
    [InlineData("sy_gnd", Facility.Aerodrome)]
    [InlineData("SY_DEL", Facility.Aerodrome)]
    [InlineData("SY_RMP", Facility.Aerodrome)]
    [InlineData("YBBN_ATIS", Facility.Atis)]
    [InlineData("BN_OBS", Facility.Unknown)]
    [InlineData("SDY", Facility.Unknown)]
    [InlineData(null, Facility.Unknown)]
    public void Facilities_ComeFromTheCallsignSuffix(string? callsign, Facility facility)
    {
        Facilities.FromCallsign(callsign).ShouldBe(facility);
    }

    [Theory]
    [InlineData("ML_OBS", true)]
    [InlineData("ml_obs", true)]
    [InlineData("SY-OBS", true)]
    [InlineData("ML-BIK_CTR", false)]
    [InlineData("OBSERVER_CTR", false)]
    [InlineData(null, false)]
    public void Observers_AreKnownByTheirSuffix(string? callsign, bool observer)
    {
        Facilities.IsObserver(callsign).ShouldBe(observer);
    }
}
