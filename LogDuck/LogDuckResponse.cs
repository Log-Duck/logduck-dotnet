namespace LogDuck;

/// <summary>
/// Response returned by the LogDuck API after successfully posting an event.
/// </summary>
public class LogDuckResponse
{
    /// <summary>Whether the event was successfully processed.</summary>
    public bool Success { get; set; }

    /// <summary>The unique identifier assigned to the event.</summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>Server timestamp when the event was recorded.</summary>
    public DateTimeOffset Time { get; set; }
}
