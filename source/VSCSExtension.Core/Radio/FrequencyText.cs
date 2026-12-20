namespace VSCSExtension.Core.Radio;

/// <summary>Text messages sent on the frequencies.</summary>
public static class FrequencyText
{
    /// <summary>
    /// The message to send for what the controller typed: addressed to the selected aircraft ("ACID, message"), unless
    /// it already starts with the aircraft's callsign. Without a callsign, the text as typed (trimmed).
    /// </summary>
    public static string AddressTo(string text, string? callsign)
    {
        text = text.Trim();
        callsign = callsign?.Trim();
        if (string.IsNullOrEmpty(callsign) || StartsWithCallsign(text, callsign!))
        {
            return text;
        }

        return $"{callsign}, {text}";
    }

    // The callsign as a whole word: "QFA1 CLIMB" and "QFA1, CLIMB" start with QFA1, "QFA12 CLIMB" does not
    static bool StartsWithCallsign(string text, string callsign)
    {
        return text.StartsWith(callsign, StringComparison.OrdinalIgnoreCase)
               && (text.Length == callsign.Length || !char.IsLetterOrDigit(text[callsign.Length]));
    }
}
