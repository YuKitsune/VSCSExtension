using System.Text.Json.Serialization;

namespace VSCSExtension.Core.Capture.Messages;

/// <summary>Someone in a recording: a <see cref="FrequencyParticipant"/> or a <see cref="CallParticipant"/>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FrequencyParticipant), "frequency")]
[JsonDerivedType(typeof(CallParticipant), "call")]
public abstract record Participant;

/// <summary>A station heard, or the controller, on a frequency.</summary>
/// <param name="Callsign">Their callsign, or null when nobody's was caught.</param>
/// <param name="PositionId">For a controller with one, their position ID (e.g. "SAN").</param>
/// <param name="FrequencyHz">The frequency, in Hz.</param>
public sealed record FrequencyParticipant(string? Callsign, string? PositionId, uint FrequencyHz) : Participant;

/// <summary>A controller on a line call.</summary>
/// <param name="PositionId">Their position ID (e.g. "SAN"), or their callsign if they have none.</param>
public sealed record CallParticipant(string PositionId) : Participant;

