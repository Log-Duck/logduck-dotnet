using System.Text.Json.Serialization;

namespace LogDuck;

/// <summary>
/// Represents an event to send to LogDuck.
/// </summary>
public class LogDuckEvent
{
    /// <summary>
    /// Event type identifier (required). Example: "user.signup", "order.completed".
    /// Max 100 characters.
    /// </summary>
    [JsonPropertyName("type")]
    public required string Type { get; set; }

    /// <summary>
    /// Short description of what happened. Max 500 characters.
    /// </summary>
    [JsonPropertyName("subject")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subject { get; set; }

    /// <summary>
    /// Session identifier for correlating related events. Max 256 characters.
    /// </summary>
    [JsonPropertyName("sessionId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SessionId { get; set; }

    /// <summary>
    /// Event timestamp. If not set, the server uses the current time.
    /// </summary>
    [JsonPropertyName("time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? Time { get; set; }

    /// <summary>
    /// Arbitrary event data payload.
    /// </summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object?>? Data { get; set; }

    /// <summary>
    /// Additional metadata for the event.
    /// </summary>
    [JsonPropertyName("metadata")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object?>? Metadata { get; set; }

    /// <summary>
    /// Emoji displayed with the event in the dashboard. Max 10 characters.
    /// </summary>
    [JsonPropertyName("emoji")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Emoji { get; set; }
}
