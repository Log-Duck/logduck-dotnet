namespace LogDuck;

/// <summary>
/// Configuration options for the LogDuck client.
/// </summary>
public class LogDuckOptions
{
    /// <summary>
    /// Your LogDuck API key (required). Must start with "ld_".
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Identifies the app or service sending events (required). Set once at startup.
    /// Max 200 characters.
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// When false (default), errors are logged via ILogger and methods return null.
    /// When true, errors throw LogDuckException.
    /// </summary>
    public bool ThrowOnError { get; set; } = false;

    /// <summary>
    /// When true (default), retries once with a 1-second delay on transient errors (5xx, network failures).
    /// An Idempotency-Key header is sent with each request so the server can deduplicate retries.
    /// </summary>
    public bool RetryEnabled { get; set; } = true;

    /// <summary>
    /// HTTP request timeout. Default is 30 seconds.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}
