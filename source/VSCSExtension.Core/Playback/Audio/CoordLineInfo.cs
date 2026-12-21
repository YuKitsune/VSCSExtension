namespace VSCSExtension.Core.Playback.Audio;

/// <summary>A hotline or coldline with a call on it.</summary>
/// <param name="Name">Who is at the other end, as the line's key names them: the position ID ("SAN"), else the controller's callsign, else the kind of line.</param>
/// <param name="Type">"Hotline" or "Coldline".</param>
/// <param name="IsOpen">Connected: the voice path is open. Otherwise it is ringing in or out.</param>
public sealed record CoordLineInfo(string Name, string Type, bool IsOpen);
