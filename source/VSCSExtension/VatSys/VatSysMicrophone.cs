using vatsys;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.VatSys;

/// <summary>The controller's microphone, from vatSys.</summary>
sealed class VatSysMicrophone : IMicrophone
{
    public bool SendingOnFrequency => Audio.Transmitting && !Audio.SelcalTransmitting && AFV.IsConnected;

    public float GainDb => AFV.InputVolume;
}
