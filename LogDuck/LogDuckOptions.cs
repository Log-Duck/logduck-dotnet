namespace LogDuck;

/// <summary>
/// Configuration options for the LogDuck client.
/// </summary>
public class LogDuckOptions
{
    /// <summary>
    /// Your LogDuck API key (required). Must start with "ld_". Surrounding whitespace, such as the
    /// newline at the end of a secret file, is trimmed; a key that still contains
    /// anything but printable ASCII is invalid configuration, and every send fails locally.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Identifies the app or service sending events (required). Set once at startup.
    /// Max 200 characters.
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// The user ID for events that set none of their own (optional, max 128 characters). For an app
    /// with one signed-in user; a change takes effect on the next send, so it can be set at sign-in
    /// and cleared at sign-out. Leave it unset on a server that handles several users, and set
    /// <see cref="LogDuckEvent.UserId"/> on each event instead.
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>
    /// The API's base URL. Default is https://api.logduck.com. Change it only to reach a different
    /// LogDuck deployment; the client appends <c>/v1/events</c>. Must be an absolute https URL;
    /// plain http, which would send the API key unencrypted, is accepted only for localhost,
    /// 127.0.0.1 and ::1.
    /// </summary>
    public string BaseUrl { get; set; } = "https://api.logduck.com";

    /// <summary>
    /// When false (default), errors are logged via ILogger and methods return null.
    /// When true, errors throw LogDuckException. Either way, cancelling the caller's token throws
    /// OperationCanceledException.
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
    /// Longest the client will wait before retrying a rate-limited (429) request, and the time a
    /// send may run beyond <see cref="Timeout"/> in total. Default is 10 seconds.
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
    /// Time limit for one attempt. Default is 30 seconds.
    /// <para>
    /// A whole send, the retry and the wait before it included, never takes longer than
    /// <c>Timeout + MaxRetryDelay</c> (40 seconds with the defaults): each attempt is limited to
    /// Timeout and to what is left of that total, and a retry is made only if its wait ends
    /// before the total runs out. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> removes both limits.
    /// </para>
    /// <para>
    /// In a configuration file write <c>"00:00:30"</c>; <c>30</c> means 30 days. A value that is zero,
    /// negative or a day or more is reported as invalid, and 30 seconds is used.
    /// </para>
    /// <para>
    /// The HttpClient's own <see cref="HttpClient.Timeout"/> applies as well. <c>AddLogDuck</c> turns
    /// it off on the client it registers; an HttpClient you pass in yourself keeps its own (100
    /// seconds unless set), and the client logs a warning when that is shorter than this.
    /// </para>
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}
