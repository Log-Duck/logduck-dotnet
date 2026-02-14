namespace LogDuck;

/// <summary>
/// Client interface for sending events to the LogDuck API.
/// </summary>
public interface ILogDuckClient
{
    /// <summary>
    /// Sends an event to LogDuck. Returns the response on success, or null if ThrowOnError is false and an error occurs.
    /// </summary>
    /// <param name="logEvent">The event to send.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The response from LogDuck, or null on error (when ThrowOnError is false).</returns>
    Task<LogDuckResponse?> SendEventAsync(LogDuckEvent logEvent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates that the client is properly configured (API key, Source).
    /// Returns true if configuration is valid, false otherwise.
    /// </summary>
    bool ValidateConfiguration();
}
