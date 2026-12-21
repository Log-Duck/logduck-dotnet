namespace LogDuck;

/// <summary>
/// Client interface for sending events to the LogDuck API.
/// </summary>
public interface ILogDuckClient
{
    /// <summary>
    /// Sends an event to LogDuck. Returns the response on success. On failure it returns null and
    /// logs a warning, or throws <see cref="LogDuckException"/> when ThrowOnError is true; that
    /// covers invalid input and data that cannot be serialised as well as server and network
    /// failures.
    /// </summary>
    /// <param name="logEvent">The event to send.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The response from LogDuck, or null on error (when ThrowOnError is false).</returns>
    /// <exception cref="LogDuckException">The send failed and ThrowOnError is true.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled, whatever ThrowOnError is.
    /// </exception>
    Task<LogDuckResponse?> SendEventAsync(LogDuckEvent logEvent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates that the client is properly configured (API key, Source).
    /// Returns true if configuration is valid, false otherwise.
    /// </summary>
    bool ValidateConfiguration();
}
