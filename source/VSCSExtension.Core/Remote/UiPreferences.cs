using System.Text.Json;
using System.Text.Json.Serialization;

namespace VSCSExtension.Core.Remote;

/// <summary>
/// The UI's own preferences, kept for it as it sends them: the backend never reads them. The extension keeps them in the
/// <c>Ui</c> section of VSCSExtension.json.
/// </summary>
public sealed class UiPreferences
{
    /// <summary>Each preference, by the UI's name for it.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Values { get; set; } = new(StringComparer.Ordinal);

    /// <summary>A copy, so the preferences handed out cannot be changed under the store.</summary>
    public UiPreferences Clone() =>
        new() { Values = Values.ToDictionary(v => v.Key, v => v.Value.Clone(), StringComparer.Ordinal) };
}
