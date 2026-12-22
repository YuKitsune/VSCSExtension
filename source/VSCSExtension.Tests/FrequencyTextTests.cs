using Shouldly;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.Tests;

public class FrequencyTextTests
{
    [Theory]
    [InlineData("climb FL350", "QFA1", "QFA1, climb FL350")]
    [InlineData("QFA1 climb FL350", "QFA1", "QFA1 climb FL350")]
    [InlineData("QFA1, climb FL350", "QFA1", "QFA1, climb FL350")]
    [InlineData("qfa1 climb FL350", "QFA1", "qfa1 climb FL350")]
    [InlineData("QFA12 climb FL350", "QFA1", "QFA1, QFA12 climb FL350")]
    [InlineData("  climb FL350  ", "QFA1", "QFA1, climb FL350")]
    [InlineData("climb FL350", null, "climb FL350")]
    [InlineData("climb FL350", "", "climb FL350")]
    public void AddressTo_PrependsTheCallsign_UnlessItIsFirst(string text, string? callsign, string expected)
    {
        FrequencyText.AddressTo(text, callsign).ShouldBe(expected);
    }
}
