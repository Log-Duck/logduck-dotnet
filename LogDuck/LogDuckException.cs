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
    /// How long to wait before sending again. On a rate limit (429) it is the server's Retry-After,
    /// or 60 seconds when the header is missing; use it to queue the event rather than drop it.
    /// On <c>EVENT_CAP_EXCEEDED</c> it is the time until the billing cycle resets when the server
    /// sent one, and null when it did not. Null on every other failure.
    /// </summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// The server's error code, e.g. <c>VALIDATION_ERROR</c>, <c>RATE_LIMIT_ERROR</c> or
    /// <c>EVENT_CAP_EXCEEDED</c>. Null when the failure did not come from a server response with
    /// a code: client-side validation, network failures and timeouts, or a body that is not
    /// LogDuck's error JSON. The one exception is a body refused locally for its size, which
    /// carries <c>PAYLOAD_TOO_LARGE</c> as the server's 413 does.
    /// </summary>
    public string? Code { get; init; }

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
