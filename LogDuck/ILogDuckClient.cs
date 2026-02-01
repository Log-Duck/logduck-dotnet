namespace LogDuck;

public interface ILogDuckClient
{
    Task<LogDuckResponse?> SendEventAsync(string type, string source, CancellationToken cancellationToken = default);

    Task<LogDuckResponse?> SendEventAsync(string type, string source, Dictionary<string, object?> data, CancellationToken cancellationToken = default);

    Task<LogDuckResponse?> SendEventAsync(LogDuckEvent logEvent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates that the client is properly configured.
    /// Returns true if configuration is valid, false otherwise.
    /// </summary>
    bool ValidateConfiguration();
}
