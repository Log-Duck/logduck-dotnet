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
    /// When true (default), retries once on transient errors: 5xx, network failures, and rate limits
    /// (429). 5xx and network failures wait 1 second; a 429 waits for the period the server asks for
    /// in its Retry-After header.
    /// An Idempotency-Key header is sent with each request so the server can deduplicate retries.
    /// </summary>
    public bool RetryEnabled { get; set; } = true;

    /// <summary>
    /// Longest the client will wait before retrying a rate-limited (429) request. Default is 10
    /// seconds.
    /// <para>
    /// The server rate-limits per API key in fixed one-minute windows, so its Retry-After can be up
    /// to 60 seconds. Blocking a caller that long is rarely acceptable, so when Retry-After exceeds
    /// this cap the client gives up immediately rather than waiting. The failure carries
    /// <see cref="LogDuckException.RetryAfter"/> so the application can queue the event and send it
    /// later instead of losing it.
    /// </para>
    /// </summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// HTTP request timeout. Default is 30 seconds.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}
