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

        _httpClient.BaseAddress = new Uri(_options.BaseUrl);
        _httpClient.DefaultRequestHeaders.Add("X-API-Key", _options.ApiKey);
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "LogDuck-DotNet/1.0");
        _httpClient.Timeout = _options.Timeout;

        if (string.IsNullOrEmpty(_options.ApiKey))
        {
            _logger?.LogWarning("LogDuck API key is not configured");
        }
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
            var url = $"/{_options.ApiVersion}/events";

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

                _logger?.LogWarning(exception, "LogDuck event failed: {Message}", message);
                return null;
            }

            var result = JsonSerializer.Deserialize<LogDuckResponse>(responseBody, JsonOptions);

            if (result is null)
            {
                var exception = new LogDuckException("Failed to deserialize response", response.StatusCode, responseBody);

                if (_options.ThrowOnError)
                    throw exception;

                _logger?.LogWarning(exception, "LogDuck event failed: {Message}", "Failed to deserialize response");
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

            _logger?.LogWarning(ex, "LogDuck event failed: {Message}", ex.Message);
            return null;
        }
    }
}
