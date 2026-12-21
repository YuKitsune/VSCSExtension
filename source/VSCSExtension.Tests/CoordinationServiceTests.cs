using Shouldly;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Tests;

public class CoordinationServiceTests
{
    [Fact]
    public void GetLines_ReturnsTheLinesOfEveryProvider_InRegistrationOrder()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var custom = new FakeCoordinationProvider("custom");
        vatSys.AddLine("a");
        custom.AddLine("b");
        vatSys.AddLine("c");

        using var service = new CoordinationService([vatSys, custom], new ImmediateMessageBus());

        service.GetLines().Select(l => l.Key.ToString()).ShouldBe(["vatsys/a", "vatsys/c", "custom/b"]);
    }

    [Fact]
    public void GetLines_LeavesOutAProviderThatFails()
    {
        var failing = new FakeCoordinationProvider("failing") { Fail = true };
        var working = new FakeCoordinationProvider("working");
        working.AddLine("a");

        using var service = new CoordinationService([failing, working], new ImmediateMessageBus());

        service.GetLines().Select(l => l.Key.ToString()).ShouldBe(["working/a"]);
    }

    [Fact]
    public async Task Commands_GoToTheProviderThatOwnsTheLine()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var custom = new FakeCoordinationProvider("custom");
        using var service = new CoordinationService([vatSys, custom], new ImmediateMessageBus());

        await service.Call(new LineKey("custom", "x"), CancellationToken.None);
        await service.Answer(new LineKey("vatsys", "y"), CancellationToken.None);
        await service.HangUp(new LineKey("custom", "z"), CancellationToken.None);

        vatSys.Calls.ShouldBe(["answer y"]);
        custom.Calls.ShouldBe(["call x", "hangup z"]);
    }

    [Fact]
    public async Task Commands_ForAnUnknownProvider_Throw()
    {
        using var service = new CoordinationService([new FakeCoordinationProvider("vatsys")], new ImmediateMessageBus());

        await Should.ThrowAsync<KeyNotFoundException>(() =>
            service.Call(new LineKey("missing", "x"), CancellationToken.None));
    }

    [Fact]
    public async Task HangUpAll_HangsUpEveryLineThatIsNotIdle()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var custom = new FakeCoordinationProvider("custom");
        vatSys.AddLine("idle");
        vatSys.AddLine("connected", LineState.Connected);
        custom.AddLine("incoming", LineState.Incoming);
        custom.AddLine("outgoing", LineState.Outgoing);
        using var service = new CoordinationService([vatSys, custom], new ImmediateMessageBus());

        await service.HangUpAll(CancellationToken.None);

        vatSys.Calls.ShouldBe(["hangup connected"]);
        custom.Calls.ShouldBe(["hangup incoming", "hangup outgoing"]);
    }

    [Fact]
    public async Task HangUpAll_LeavesAnAtisBeingHeard()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var atis = new FakeCoordinationProvider("atis");
        vatSys.AddLine("connected", LineState.Connected);
        atis.AddLine("YSSY_ATIS", LineState.Connected, LineType.AtisMonitor);
        using var service = new CoordinationService([vatSys, atis], new ImmediateMessageBus());

        await service.HangUpAll(CancellationToken.None);

        vatSys.Calls.ShouldBe(["hangup connected"]);
        atis.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void GetTabs_PutsNoAtisOnATab()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var atis = new FakeCoordinationProvider("atis");
        vatSys.AddLine("a");
        atis.AddLine("YSSY_ATIS", type: LineType.AtisMonitor);
        using var service = new CoordinationService([vatSys, atis], new ImmediateMessageBus());

        var tab = service.GetTabs().ShouldHaveSingleItem();
        tab.Keys.Select(k => k.Line.ToString()).ShouldBe(["vatsys/a"]);
    }

    [Fact]
    public void GetTabs_WithOnlyAtises_HasNoTab()
    {
        var atis = new FakeCoordinationProvider("atis");
        atis.AddLine("YSSY_ATIS", type: LineType.AtisMonitor);
        using var service = new CoordinationService([atis], new ImmediateMessageBus());

        service.GetTabs().ShouldBeEmpty();
        service.GetLines().ShouldHaveSingleItem();
    }

    [Fact]
    public void LinesChanged_IsPublished_WithEveryProvidersLines_WhenAnyChanges()
    {
        var bus = new ImmediateMessageBus();
        var vatSys = new FakeCoordinationProvider("vatsys") { Bus = bus };
        var custom = new FakeCoordinationProvider("custom") { Bus = bus };
        vatSys.AddLine("SDY");
        custom.AddLine("BYP");
        using var service = new CoordinationService([vatSys, custom], bus);
        var published = new List<LinesChanged>();
        using var subscription = bus.Subscribe<LinesChanged>(published.Add);

        vatSys.RaiseLinesChanged();
        custom.RaiseLinesChanged();
        new FakeCoordinationProvider("unknown") { Bus = bus }.RaiseLinesChanged();

        published.Count.ShouldBe(2);
        published[^1].Lines.Select(l => l.Key.Id).ShouldBe(["SDY", "BYP"]);
        published[^1].Tabs.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Calling_PublishesTheLineDialled_BeforeTheProviderCalls()
    {
        var bus = new ImmediateMessageBus();
        var vatSys = new FakeCoordinationProvider("vatsys");
        using var service = new CoordinationService([vatSys], bus);
        var callsWhenDialled = -1;
        using var subscription = bus.Subscribe<LineDialled>(m =>
        {
            m.Line.ShouldBe(new LineKey("vatsys", "SDY"));
            callsWhenDialled = vatSys.Calls.Count;
        });

        await service.Call(new LineKey("vatsys", "SDY"), CancellationToken.None);

        callsWhenDialled.ShouldBe(0);
        vatSys.Calls.ShouldBe(["call SDY"]);
    }
    [Fact]
    public void Constructor_RejectsTwoProvidersWithTheSameId()
    {
        Should.Throw<ArgumentException>(() =>
            new CoordinationService([new FakeCoordinationProvider("x"), new FakeCoordinationProvider("x")], new ImmediateMessageBus()));
    }
}
