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
    /// <remarks>
    /// Sent as <c>sessionid</c>. A CloudEvents extension attribute name must be
    /// lowercase alphanumeric, so the wire name differs from the C# property.
    /// </remarks>
    [JsonPropertyName("sessionid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SessionId { get; set; }

    /// <summary>
    /// Human-readable summary of the event. Max 500 characters.
    /// </summary>
    /// <remarks>
    /// This is what a push notification shows. Without it the notification body
    /// falls back to listing the first few <see cref="Data"/> keys.
    /// </remarks>
    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; set; }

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
    /// Emoji displayed with the event in the dashboard. Max 10 characters.
    /// </summary>
    [JsonPropertyName("emoji")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Emoji { get; set; }
}
