using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LogDuck;

public class LogDuckClient : ILogDuckClient
{
    private readonly HttpClient _httpClient;
    private readonly LogDuckOptions _options;
    private readonly ILogger<LogDuckClient>? _logger;
    private readonly string? _sourcePrefix;

    private const int MaxSourcePrefixLength = 20;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public LogDuckClient(
        HttpClient httpClient,
        IOptions<LogDuckOptions> options,
        ILogger<LogDuckClient>? logger = null)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        _httpClient.BaseAddress = new Uri("https://api.logduck.com");
        _httpClient.Timeout = TimeSpan.FromSeconds(30);

        if (string.IsNullOrEmpty(_options.ApiKey))
        {
            LogWarning("LogDuck API key is not configured - all requests will fail");
        }

        if (!string.IsNullOrWhiteSpace(_options.SourcePrefix))
        {
            if (_options.SourcePrefix.Length > MaxSourcePrefixLength)
            {
                LogWarning($"LogDuck SourcePrefix exceeds {MaxSourcePrefixLength} characters and will be ignored");
            }
            else
            {
                _sourcePrefix = _options.SourcePrefix;
            }
        }

        _httpClient.DefaultRequestHeaders.Add("X-API-Key", _options.ApiKey);
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "LogDuck-DotNet/1.0");
    }

    private void LogWarning(string message, Exception? exception = null)
    {
        if (_logger != null)
        {
            if (exception != null)
                _logger.LogWarning(exception, message);
            else
                _logger.LogWarning(message);
        }
        else
        {
            // Fallback: write to Debug output so developers can see issues
            Debug.WriteLine($"[LogDuck Warning] {message}");
            if (exception != null)
                Debug.WriteLine($"[LogDuck Exception] {exception}");
        }
    }

    public bool ValidateConfiguration()
    {
        var isValid = true;

        if (string.IsNullOrEmpty(_options.ApiKey))
        {
            LogWarning("LogDuck validation failed: API key is not configured");
            isValid = false;
        }

        if (_httpClient.BaseAddress == null)
        {
            LogWarning("LogDuck validation failed: BaseUrl is not set");
            isValid = false;
        }

        return isValid;
    }

    public async Task<LogDuckResponse?> SendEventAsync(LogDuckEvent logEvent, CancellationToken cancellationToken = default)
    {
        try
        {
            var url = "/v1/events";

            var eventToSend = logEvent;
            if (_sourcePrefix != null && !string.IsNullOrEmpty(logEvent.Source))
            {
                eventToSend = new LogDuckEvent
                {
                    Type = logEvent.Type,
                    Source = $"{_sourcePrefix}:{logEvent.Source}",
                    Subject = logEvent.Subject,
                    SessionId = logEvent.SessionId,
                    Time = logEvent.Time,
                    Data = logEvent.Data,
                    Metadata = logEvent.Metadata,
                    Emoji = logEvent.Emoji
                };
            }

            using var response = await _httpClient.PostAsJsonAsync(url, eventToSend, JsonOptions, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var message = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "Invalid API key",
                    HttpStatusCode.Forbidden => "API key expired or unauthorized",
                    HttpStatusCode.BadRequest => "Validation error",
                    _ => $"Request failed with status {(int)response.StatusCode}"
                };

                var exception = new LogDuckException(message, response.StatusCode, responseBody);

                if (_options.ThrowOnError)
                    throw exception;

                LogWarning($"LogDuck event failed: {message}", exception);
                return null;
            }

            var result = JsonSerializer.Deserialize<LogDuckResponse>(responseBody, JsonOptions);

            if (result is null)
            {
                var exception = new LogDuckException("Failed to deserialize response", response.StatusCode, responseBody);

                if (_options.ThrowOnError)
                    throw exception;

                LogWarning("LogDuck event failed: Failed to deserialize response", exception);
                return null;
            }

            return result;
        }
        catch (LogDuckException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_options.ThrowOnError)
                throw new LogDuckException(ex.Message, HttpStatusCode.InternalServerError, null, ex);

            LogWarning($"LogDuck event failed: {ex.Message}", ex);
            return null;
        }
    }
}
