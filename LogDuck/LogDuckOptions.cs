namespace LogDuck;

public class LogDuckOptions
{
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Optional prefix prepended to all event sources (e.g., "production" results in "production:order-service").
    /// Max 20 characters.
    /// </summary>
    public string? SourcePrefix { get; set; }

    /// <summary>
    /// When false (default), errors are logged via ILogger and methods return null.
    /// When true, errors throw LogDuckException.
    /// </summary>
    public bool ThrowOnError { get; set; } = false;
}
