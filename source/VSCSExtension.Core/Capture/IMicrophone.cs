namespace VSCSExtension.Core.Capture;

/// <summary>The controller's microphone, as it goes out on the frequencies. Can be read on any thread, quickly.</summary>
public interface IMicrophone
{
    /// <summary>
    /// A frequency transmission is going out now: the controller is transmitting, the voice server is connected, and it is not a
    /// SELCAL.
    /// </summary>
    bool SendingOnFrequency { get; }

    /// <summary>How much the microphone is boosted (or cut) before it is sent, in dB.</summary>
    float GainDb { get; }
}
