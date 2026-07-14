using System.Net;

namespace LogDuck;

/// <summary>
/// Exception thrown by the LogDuck client on API errors or configuration failures.
/// </summary>
public class LogDuckException : Exception
{
    /// <summary>HTTP status code from the failed request.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>Raw response body from the failed request, if available.</summary>
    public string? ResponseBody { get; }

    /// <summary>
    /// How long the server asked the caller to wait before retrying, from the Retry-After header.
    /// Set on rate-limit (429) failures; null otherwise. Use it to queue or back off rather than
    /// dropping the event.
    /// </summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// Creates a new LogDuckException.
    /// </summary>
    public LogDuckException(string message, HttpStatusCode statusCode, string? responseBody = null)
        : base(message)
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }

    /// <summary>
    /// Creates a new LogDuckException with an inner exception.
    /// </summary>
    public LogDuckException(string message, HttpStatusCode statusCode, string? responseBody, Exception innerException)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }
}
