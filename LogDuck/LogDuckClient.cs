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
    private readonly string _apiVersion;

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

        // Validate and apply BaseUrl with fallback
        if (!TrySetBaseAddress(_options.BaseUrl))
        {
            LogWarning("LogDuck BaseUrl is invalid, using default: https://api.logduck.com");
            _httpClient.BaseAddress = new Uri("https://api.logduck.com");
        }

        // Validate and apply Timeout with fallback
        if (_options.Timeout <= TimeSpan.Zero)
        {
            LogWarning("LogDuck Timeout must be positive, using default: 30 seconds");
            _httpClient.Timeout = TimeSpan.FromSeconds(30);
        }
        else
        {
            _httpClient.Timeout = _options.Timeout;
        }

        // Validate ApiVersion
        if (string.IsNullOrWhiteSpace(_options.ApiVersion) || _options.ApiVersion.Contains('/'))
        {
            LogWarning("LogDuck ApiVersion is invalid, using default: v1");
            _apiVersion = "v1";
        }
        else
        {
            _apiVersion = _options.ApiVersion;
        }

        // Warn about missing API key
        if (string.IsNullOrEmpty(_options.ApiKey))
        {
            LogWarning("LogDuck API key is not configured - all requests will fail");
        }

        _httpClient.DefaultRequestHeaders.Add("X-API-Key", _options.ApiKey);
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "LogDuck-DotNet/1.0");
    }

    private bool TrySetBaseAddress(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        try
        {
            _httpClient.BaseAddress = new Uri(url);
            return true;
        }
        catch (UriFormatException)
        {
            return false;
        }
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

    public Task<LogDuckResponse?> SendEventAsync(string type, string source, CancellationToken cancellationToken = default)
    {
        return SendEventAsync(new LogDuckEvent { Type = type, Source = source }, cancellationToken);
    }

    public Task<LogDuckResponse?> SendEventAsync(string type, string source, Dictionary<string, object?> data, CancellationToken cancellationToken = default)
    {
        return SendEventAsync(new LogDuckEvent { Type = type, Source = source, Data = data }, cancellationToken);
    }

    public async Task<LogDuckResponse?> SendEventAsync(LogDuckEvent logEvent, CancellationToken cancellationToken = default)
    {
        try
        {
            var url = $"/{_apiVersion}/events";

            using var response = await _httpClient.PostAsJsonAsync(url, logEvent, JsonOptions, cancellationToken);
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
