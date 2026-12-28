using Shouldly;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Tests;

public class CoordinationServiceTests
{
    [Fact]
    public void TheSettings_AreTheSavedOnes()
    {
        var store = new FakeSettingsProvider<CoordinationSettings>(new CoordinationSettings { CanHaveSimultaneousCalls = false });

        using var service = new CoordinationService([], new ImmediateMessageBus(), store);

        service.GetSettings().CanHaveSimultaneousCalls.ShouldBeFalse();
    }

    [Fact]
    public void SimultaneousCalls_AreAllowed_ByDefault()
    {
        new CoordinationSettings().CanHaveSimultaneousCalls.ShouldBeTrue();
    }

    [Fact]
    public void SectorLines_AreLeftOut_ByDefault()
    {
        new CoordinationSettings().ShouldIncludeSectorLines.ShouldBeFalse();
    }

    [Fact]
    public void UpdatingTheSettings_SavesThem_AndPublishesThem()
    {
        var bus = new ImmediateMessageBus();
        var store = new FakeSettingsProvider<CoordinationSettings>();
        var published = new List<bool>();
        using var subscription = bus.Subscribe<CoordinationSettingsChanged>(m => published.Add(m.Settings.CanHaveSimultaneousCalls));
        using var service = new CoordinationService([], bus, store);

        var applied = service.UpdateSettings(new CoordinationSettings { CanHaveSimultaneousCalls = false });

        applied.CanHaveSimultaneousCalls.ShouldBeFalse();
        store.Settings.CanHaveSimultaneousCalls.ShouldBeFalse();
        service.GetSettings().CanHaveSimultaneousCalls.ShouldBeFalse();
        published.ShouldBe([false]);
    }

    [Fact]
    public void GetLines_ReturnsTheLinesOfEveryProvider_InRegistrationOrder()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var custom = new FakeCoordinationProvider("custom");
        vatSys.AddLine("a");
        custom.AddLine("b");
        vatSys.AddLine("c");

        using var service = new CoordinationService([vatSys, custom], new ImmediateMessageBus(), new FakeSettingsProvider<CoordinationSettings>());

        service.GetLines().Select(l => l.Key.ToString()).ShouldBe(["vatsys/a", "vatsys/c", "custom/b"]);
    }

    [Fact]
    public void GetLines_LeavesOutAProviderThatFails()
    {
        var failing = new FakeCoordinationProvider("failing") { Fail = true };
        var working = new FakeCoordinationProvider("working");
        working.AddLine("a");

        using var service = new CoordinationService([failing, working], new ImmediateMessageBus(), new FakeSettingsProvider<CoordinationSettings>());

        service.GetLines().Select(l => l.Key.ToString()).ShouldBe(["working/a"]);
    }

    [Fact]
    public async Task Commands_GoToTheProviderThatOwnsTheLine()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var custom = new FakeCoordinationProvider("custom");
        using var service = new CoordinationService([vatSys, custom], new ImmediateMessageBus(), new FakeSettingsProvider<CoordinationSettings>());

        await service.Call(new LineKey("custom", "x"), CancellationToken.None);
        await service.Answer(new LineKey("vatsys", "y"), CancellationToken.None);
        await service.HangUp(new LineKey("custom", "z"), CancellationToken.None);

        vatSys.Calls.ShouldBe(["answer y"]);
        custom.Calls.ShouldBe(["call x", "hangup z"]);
    }

    [Fact]
    public async Task Commands_ForAnUnknownProvider_Throw()
    {
        using var service = new CoordinationService([new FakeCoordinationProvider("vatsys")], new ImmediateMessageBus(), new FakeSettingsProvider<CoordinationSettings>());

        await Should.ThrowAsync<KeyNotFoundException>(() =>
            service.Call(new LineKey("missing", "x"), CancellationToken.None));
    }

    [Fact]
    public async Task HangUpAll_HangsUpTheConnectedAndOutgoingCalls_AndLeavesTheQueueRinging()
    {
        var vatSys = new FakeCoordinationProvider("vatsys");
        var custom = new FakeCoordinationProvider("custom");
        vatSys.AddLine("idle");
        vatSys.AddLine("connected", LineState.Connected);
        custom.AddLine("incoming", LineState.Incoming);
        custom.AddLine("outgoing", LineState.Outgoing);
        using var service = new CoordinationService([vatSys, custom], new ImmediateMessageBus(), new FakeSettingsProvider<CoordinationSettings>());

        await service.HangUpAll(CancellationToken.None);

        vatSys.Calls.ShouldBe(["hangup connected"]);
        custom.Calls.ShouldBe(["hangup outgoing"]);
    }

    [Fact]
    public void LinesChanged_IsPublished_WithEveryProvidersLines_WhenAnyChanges()
    {
        var bus = new ImmediateMessageBus();
        var vatSys = new FakeCoordinationProvider("vatsys") { Bus = bus };
        var custom = new FakeCoordinationProvider("custom") { Bus = bus };
        vatSys.AddLine("SDY");
        custom.AddLine("BYP");
        using var service = new CoordinationService([vatSys, custom], bus, new FakeSettingsProvider<CoordinationSettings>());
        var published = new List<LinesChanged>();
        using var subscription = bus.Subscribe<LinesChanged>(published.Add);

        vatSys.RaiseLinesChanged();
        custom.RaiseLinesChanged();
        new FakeCoordinationProvider("unknown") { Bus = bus }.RaiseLinesChanged();

        published.Count.ShouldBe(2);
        published[^1].Lines.Select(l => l.Key.Id).ShouldBe(["SDY", "BYP"]);
    }

    [Fact]
    public async Task Calling_PublishesTheLineDialled_BeforeTheProviderCalls()
    {
        var bus = new ImmediateMessageBus();
        var vatSys = new FakeCoordinationProvider("vatsys");
        using var service = new CoordinationService([vatSys], bus, new FakeSettingsProvider<CoordinationSettings>());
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
            new CoordinationService([new FakeCoordinationProvider("x"), new FakeCoordinationProvider("x")], new ImmediateMessageBus(), new FakeSettingsProvider<CoordinationSettings>()));
    }
}
