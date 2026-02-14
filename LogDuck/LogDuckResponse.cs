using System.Text.Json.Serialization;

namespace LogDuck;

/// <summary>
/// Response returned by the LogDuck API after successfully posting an event.
/// </summary>
public class LogDuckResponse
{
    /// <summary>Whether the event was successfully processed.</summary>
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    /// <summary>The unique identifier assigned to the event.</summary>
    [JsonPropertyName("eventId")]
    public string EventId { get; set; } = string.Empty;

    /// <summary>Server timestamp when the event was recorded.</summary>
    [JsonPropertyName("time")]
    public DateTimeOffset Time { get; set; }
}
