using System.Net;

namespace LogDuck;

/// <summary>
/// Exception thrown by the LogDuck client on API errors or configuration failures.
/// </summary>
public class LogDuckException : Exception
{
    /// <summary>
    /// The server's HTTP status code. Null when no response arrived: a network failure or a
    /// timeout. 400 (413 for an oversized body) when the client refused the event itself.
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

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
    public LogDuckException(
        string message, HttpStatusCode? statusCode = null, string? responseBody = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }
}
