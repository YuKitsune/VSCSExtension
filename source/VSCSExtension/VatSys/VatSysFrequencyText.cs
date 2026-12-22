using System.Reflection;
using vatsys;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.VatSys;

/// <summary>Sends text on the frequencies as vatSys's own VSCS did. Use on vatSys's UI thread.</summary>
sealed class VatSysFrequencyText : IFrequencyText
{
    // vatSys's VSCS sent through this: the frequencies, to (empty), the message, wants a response, responding to, close
    // request, direct text. Direct text keeps vatSys from opening its current messages window for the controller's own
    // message. Not public, so it is looked up.
    static readonly MethodInfo? SendRadioMessageMethod = typeof(Network).GetMethod(
        "SendRadioMessage",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
        null,
        [typeof(IList<int>), typeof(string), typeof(string), typeof(bool), typeof(RadioMessage), typeof(bool), typeof(bool)],
        null);

    static readonly FieldInfo? NetworkInstanceField =
        typeof(Network).GetField("Instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    public void Send(IReadOnlyList<uint> frequenciesHz, string message)
    {
        if (SendRadioMessageMethod is null || NetworkInstanceField?.GetValue(null) is not Network network)
        {
            throw new InvalidOperationException("Cannot send text on the frequencies in this version of vatSys");
        }

        // vatSys's own numbers for the frequencies (FSD's), from its VSCS frequencies
        var frequencies = Audio.VSCSFrequencies
            .Where(f => f is not null && frequenciesHz.Contains(f.Frequency))
            .Select(f => f.GetFSDFrequency())
            .Distinct()
            .ToList();
        try
        {
            SendRadioMessageMethod.Invoke(network, [frequencies, "", message, false, null, false, true]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new InvalidOperationException($"Cannot send text on the frequencies: {ex.InnerException.Message}",
                ex.InnerException);
        }
    }
}
