using VSCSExtension.Core.Playback.Audio;


namespace VSCSExtension.Core.SayAgain;

/// <summary>The pilot selected on the radar, whose calls the PLAY BACK list highlights.</summary>
/// <param name="Callsign">The aircraft's callsign.</param>
/// <param name="Name">The pilot's name, if known.</param>
public sealed record SelectedPilot(string Callsign, string? Name);

/// <summary>
/// What Say Again needs to know from the controller's radio and lines, as the extension sees them in vatSys.
/// </summary>
/// <remarks>
/// Read from Say Again's own timer threads and from vatSys's audio threads, so every member must be safe to call from
/// any thread and quick. A provider caches what it can only read on its own UI thread.
/// </remarks>
public interface ISayAgainRadio
{
    /// <summary>Push to talk is held (the controller is keying the radio, whether or not anything goes out).</summary>
    bool Transmitting { get; }

    /// <summary>
    /// A frequency transmission is going out: push to talk is held, Audio for VATSIM is connected, and it is not a
    /// SELCAL. Own transmissions are recorded while this is true.
    /// </summary>
    bool TransmittingOnFrequency { get; }

    /// <summary>The first frequency the controller transmits on (0 if none) and the controller's callsign.</summary>
    (uint FrequencyHz, string? Callsign) DescribeTransmit();

    /// <summary>The gain, in dB, that Audio for VATSIM applies to the microphone before sending.</summary>
    float MicGainDb { get; }

    /// <summary>A frequency the controller listens to is receiving a call now.</summary>
    bool Receiving { get; }

    /// <summary>The frequencies a station is calling on now, over the controller's own transmission.</summary>
    IReadOnlyList<uint> CalledOverFrequencies();

    /// <summary>The hotlines and coldlines that are not closed, with who they are to.</summary>
    IReadOnlyList<LineInfo> ActiveLines();

    /// <summary>The name to keep with a frequency's calls, e.g. "BIK 125.600".</summary>
    string FrequencyName(uint frequencyHz);

    /// <summary>The pilot selected on the radar, or null.</summary>
    SelectedPilot? SelectedPilot();

    /// <summary>The controller is connected as ATC, so a break can be requested.</summary>
    bool CanRequestBreak();

    /// <summary>The controller's Request Break is on.</summary>
    bool RequestBreakOn();

    /// <summary>Turns Request Break on or off. Only called through the UI thread runner given to the service.</summary>
    void ToggleRequestBreak();

    /// <summary>Lines about what Say Again is hooked into, for the settings page. No callsigns or frequencies.</summary>
    IReadOnlyList<string> Status();
}
