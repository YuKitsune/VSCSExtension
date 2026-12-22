using Shouldly;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Tests;

/// <summary>Radio Messages: its title, who may send, who a message is addressed to, and sending.</summary>
public sealed class RadioMessageServiceTests : IDisposable
{
    sealed class FakeFrequencyText : IFrequencyText
    {
        public List<(IReadOnlyList<uint> Frequencies, string Message)> Sent { get; } = [];

        public void Send(IReadOnlyList<uint> frequenciesHz, string message) => Sent.Add((frequenciesHz, message));
    }

    readonly ImmediateMessageBus _bus = new();
    readonly FakeFrequencyText _text = new();
    readonly RadioMessageService _chat;

    public RadioMessageServiceTests()
    {
        _chat = new RadioMessageService(_text, _bus);
    }

    public void Dispose() => _chat.Dispose();

    static RadioStation Station(string id, uint frequency, bool receive, bool transmit) =>
        new(id, id, frequency, receive, transmit, Receiving: false, []);

    void Controller() => _bus.Publish(new SessionChanged(new SessionInfo(true, "ML-BIK_CTR", CanTransmit: true)));

    void Stations(params RadioStation[] stations) => _bus.Publish(new RadioStationsChanged(stations));

    [Fact]
    public void TheTitle_ListsTheFrequenciesReceived_InTheOrderOfTheVscs()
    {
        var before = _chat.State.Title;

        Stations(
            Station("a", 124_200_000, receive: true, transmit: false),
            Station("b", 118_500_000, receive: true, transmit: true),
            Station("c", 118_500_000, receive: true, transmit: true),
            Station("d", 132_200_000, receive: false, transmit: false));

        before.ShouldBe("Radio Messages");
        _chat.State.Title.ShouldBe("Radio Messages - 124.200 / 118.500");
    }

    [Fact]
    public void TheTitle_LeavesOutGuardAndUnicom()
    {
        Stations(
            Station("a", 124_200_000, receive: true, transmit: true),
            Station("guard", 121_500_000, receive: true, transmit: false) with { Special = SpecialFrequency.Guard });

        _chat.State.Title.ShouldBe("Radio Messages - 124.200");
    }

    [Fact]
    public void OnlyAController_MaySend()
    {
        var disconnected = _chat.State.CanSend;
        _bus.Publish(new SessionChanged(new SessionInfo(true, "ML-BIK_OBS", CanTransmit: false)));
        var observer = _chat.State.CanSend;
        Controller();

        disconnected.ShouldBeFalse();
        observer.ShouldBeFalse();
        _chat.State.CanSend.ShouldBeTrue();
    }

    [Fact]
    public void TheAddressee_IsTheSelectedAircraft_UntilDismissed_OrTheControllerConnectsOrDisconnects()
    {
        Controller();
        _chat.Select(" qfa1 ");
        var selected = _chat.State.Addressee;
        _chat.Dismiss();
        var dismissed = _chat.State.Addressee;
        _chat.Select("VOZ2");
        var another = _chat.State.Addressee;
        _bus.Publish(new SessionChanged(new SessionInfo(false, null)));
        var disconnected = _chat.State.Addressee;
        Controller();

        selected.ShouldBe("QFA1");
        dismissed.ShouldBeNull();
        another.ShouldBe("VOZ2");
        disconnected.ShouldBeNull();
        _chat.State.Addressee.ShouldBeNull();
    }

    [Fact]
    public void Sending_AddressesTheMessage_OnEveryFrequencyTransmitting()
    {
        Controller();
        Stations(
            Station("a", 118_500_000, receive: true, transmit: true),
            Station("b", 124_200_000, receive: true, transmit: false),
            Station("c", 132_200_000, receive: true, transmit: true));
        _chat.Select("QFA1");

        _chat.Send("  climb FL350 ").ShouldBeTrue();

        var sent = _text.Sent.ShouldHaveSingleItem();
        sent.Frequencies.ShouldBe([118_500_000u, 132_200_000u]);
        sent.Message.ShouldBe("QFA1, climb FL350");
    }

    [Fact]
    public void NothingIsSent_WithoutText_OrByAnObserver()
    {
        Stations(Station("a", 118_500_000, receive: true, transmit: true));
        _bus.Publish(new SessionChanged(new SessionInfo(true, "ML-BIK_OBS", CanTransmit: false)));
        var observer = _chat.Send("climb FL350");
        Controller();

        observer.ShouldBeFalse();
        _chat.Send("   ").ShouldBeFalse();
        _text.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void WithNoFrequencyTransmitting_SendingSaysWhy()
    {
        Controller();
        Stations(Station("a", 118_500_000, receive: true, transmit: false));

        Should.Throw<InvalidOperationException>(() => _chat.Send("climb FL350"))
            .Message.ShouldBe("Cannot broadcast text. Not transmitting on any frequencies");
    }

    [Fact]
    public void TheWindowHears_WhenTheSessionOrStationsChangeWhatItShows()
    {
        var published = new List<RadioMessagesState>();
        using var subscription = _bus.Subscribe<RadioMessagesChanged>(m => published.Add(m.State));

        Controller();
        Stations(Station("a", 118_500_000, receive: true, transmit: true));

        published.Select(s => s.CanSend).ShouldBe([true, true]);
        published[^1].Title.ShouldBe("Radio Messages - 118.500");
    }
}
