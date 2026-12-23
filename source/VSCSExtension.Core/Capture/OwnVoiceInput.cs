using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// The controller's microphone, as AFV sends it on frequency: writes the gate (transmitting on a transmit frequency) and,
/// while it is open, the audio, at the gain AFV sends it at. Thread-safe.
/// </summary>
public sealed class OwnVoiceInput(ICaptureWriter writer, IMicrophone microphone)
{
    readonly object _sync = new();
    bool _sending;
    float _scale = 1 / AudioFormat.StorageHeadroom;
    short[] _samples = new short[AudioFormat.SampleRate / 10];

    /// <summary>16-bit little-endian mono 48 kHz audio from the microphone, as AFV captures it.</summary>
    public void Feed(byte[] pcm16, int offset, int byteCount)
    {
        lock (_sync)
        {
            FollowGate();
            if (!_sending)
            {
                return;
            }

            if (_samples.Length < byteCount / 2)
            {
                _samples = new short[byteCount / 2];
            }

            var count = CaptureFormat.FromPcm16(pcm16, offset, byteCount, _samples, _scale);
            writer.Audio(SourceId.OwnFrequency, _samples, count);
        }
    }

    /// <summary>Notices the transmission end when no audio comes. Call regularly.</summary>
    public void Tick()
    {
        lock (_sync)
        {
            FollowGate();
        }
    }

    // Under _sync
    void FollowGate()
    {
        var sending = microphone.SendingOnFrequency;
        if (sending == _sending)
        {
            return;
        }

        _sending = sending;
        if (sending)
        {
            // AFV boosts or cuts the mic by vatSys's input volume (dB) before sending it: match what was sent
            float gain;
            try
            {
                gain = (float)AudioLevel.Gain(Math.Max(-18f, Math.Min(18f, microphone.GainDb)));
            }
            catch
            {
                gain = 1f;
            }

            _scale = gain / AudioFormat.StorageHeadroom;
        }

        writer.Gate(SourceId.OwnFrequency, sending);
    }
}
