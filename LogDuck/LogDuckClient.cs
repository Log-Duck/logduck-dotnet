using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LogDuck;

/// <summary>
/// Client for sending events to the LogDuck API.
/// </summary>
public class LogDuckClient : ILogDuckClient
{
    private readonly HttpClient _httpClient;
    private readonly LogDuckOptions _options;
    private readonly ILogger<LogDuckClient>? _logger;
    private readonly string _userAgent;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Creates a new LogDuckClient instance.
    /// </summary>
    public LogDuckClient(
        HttpClient httpClient,
        IOptions<LogDuckOptions> options,
        ILogger<LogDuckClient>? logger = null)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        _userAgent = $"LogDuck-DotNet/{version?.Major}.{version?.Minor}.{version?.Build}";

        _httpClient.BaseAddress = new Uri("https://api.logduck.com");
        _httpClient.Timeout = _options.Timeout;
        _httpClient.DefaultRequestHeaders.Add("X-API-Key", _options.ApiKey);
        _httpClient.DefaultRequestHeaders.Add("User-Agent", _userAgent);

        if (string.IsNullOrEmpty(_options.ApiKey))
            LogWarning("LogDuck API key is not configured - all requests will fail");

        if (string.IsNullOrEmpty(_options.Source))
            LogWarning("LogDuck Source is not configured - all requests will fail");
    }

    /// <inheritdoc />
    public bool ValidateConfiguration()
    {
        var isValid = true;

        if (string.IsNullOrEmpty(_options.ApiKey))
        {
            LogWarning("LogDuck validation failed: API key is not configured");
            isValid = false;
        }
        else if (!_options.ApiKey.StartsWith("ld_"))
        {
            LogWarning("LogDuck validation failed: API key must start with 'ld_'");
            isValid = false;
        }

        if (string.IsNullOrEmpty(_options.Source))
        {
            LogWarning("LogDuck validation failed: Source is not configured");
            isValid = false;
        }
        else if (_options.Source.Length > 200)
        {
            LogWarning("LogDuck validation failed: Source exceeds 200 characters");
            isValid = false;
        }

        return isValid;
    }

    /// <inheritdoc />
    public async Task<LogDuckResponse?> SendEventAsync(LogDuckEvent logEvent, CancellationToken cancellationToken = default)
    {
        var validationError = ValidateEvent(logEvent);
        if (validationError != null)
        {
            var exception = new LogDuckException(validationError, HttpStatusCode.BadRequest);
            if (_options.ThrowOnError)
                throw exception;

            LogWarning($"LogDuck validation failed: {validationError}");
            return null;
        }

        var idempotencyKey = Guid.NewGuid().ToString();
        var payload = BuildPayload(logEvent);

        var result = await SendWithRetryAsync(payload, idempotencyKey, cancellationToken);
        return result;
    }

    private string? ValidateEvent(LogDuckEvent logEvent)
    {
        if (string.IsNullOrWhiteSpace(logEvent.Type))
            return "Type is required";
        if (logEvent.Type.Length > 100)
            return "Type exceeds 100 characters";
        if (string.IsNullOrEmpty(_options.Source))
            return "Source is not configured";
        if (_options.Source.Length > 200)
            return "Source exceeds 200 characters";
        if (logEvent.Subject?.Length > 500)
            return "Subject exceeds 500 characters";
        if (logEvent.SessionId?.Length > 256)
            return "SessionId exceeds 256 characters";
        if (logEvent.Message?.Length > 500)
            return "Message exceeds 500 characters";
        if (logEvent.Emoji?.Length > 10)
            return "Emoji exceeds 10 characters";

        return null;
    }

    private EventPayload BuildPayload(LogDuckEvent logEvent)
    {
        return new EventPayload
        {
            Type = logEvent.Type,
            Source = _options.Source,
            Subject = logEvent.Subject,
            SessionId = logEvent.SessionId,
            Message = logEvent.Message,
            Time = logEvent.Time,
            Data = logEvent.Data,
            Emoji = logEvent.Emoji
        };
    }

    private async Task<LogDuckResponse?> SendWithRetryAsync(
        EventPayload payload, string idempotencyKey, CancellationToken cancellationToken)
    {
        var maxAttempts = _options.RetryEnabled ? 2 : 1;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/events");
                request.Content = JsonContent.Create(payload, options: JsonOptions);
                request.Headers.Add("Idempotency-Key", idempotencyKey);

                using var response = await _httpClient.SendAsync(request, cancellationToken);
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    var result = JsonSerializer.Deserialize<LogDuckResponse>(responseBody, JsonOptions);
                    if (result is null)
                    {
                        var ex = new LogDuckException("Failed to deserialize response", response.StatusCode, responseBody);
                        if (_options.ThrowOnError) throw ex;
                        LogWarning("LogDuck event failed: Failed to deserialize response", ex);
                        return null;
                    }
                    return result;
                }

                // 429 = rate limited. Retryable, unlike other 4xx: the server tells us when the
                // current window resets, and the same Idempotency-Key makes the retry safe.
                if ((int)response.StatusCode == 429)
                {
                    var retryAfter = GetRetryAfter(response);

                    if (attempt < maxAttempts && retryAfter <= _options.MaxRetryDelay)
                    {
                        LogWarning($"LogDuck rate limited, retrying in {retryAfter.TotalSeconds:0.#}s...");
                        await Task.Delay(retryAfter, cancellationToken);
                        continue;
                    }

                    // Either out of attempts, or the wait is longer than the caller should be
                    // blocked for. Surface RetryAfter so the app can queue the event rather than
                    // silently lose it.
                    var rateLimitEx = new LogDuckException(
                        $"Rate limit exceeded. Retry after {retryAfter.TotalSeconds:0.#}s.",
                        response.StatusCode, responseBody)
                    {
                        RetryAfter = retryAfter
                    };
                    if (_options.ThrowOnError) throw rateLimitEx;
                    LogWarning($"LogDuck event dropped: rate limit exceeded, retry after {retryAfter.TotalSeconds:0.#}s", rateLimitEx);
                    return null;
                }

                // Other 4xx = client error, don't retry
                if ((int)response.StatusCode >= 400 && (int)response.StatusCode < 500)
                {
                    var message = response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => "Invalid API key",
                        HttpStatusCode.Forbidden => "API key expired or unauthorized",
                        HttpStatusCode.BadRequest => "Validation error",
                        _ => $"Request failed with status {(int)response.StatusCode}"
                    };

                    var ex = new LogDuckException(message, response.StatusCode, responseBody);
                    if (_options.ThrowOnError) throw ex;
                    LogWarning($"LogDuck event failed: {message}", ex);
                    return null;
                }

                // 5xx = server error, retry if we have attempts left
                if (attempt < maxAttempts)
                {
                    LogWarning($"LogDuck request failed with status {(int)response.StatusCode}, retrying...");
                    await Task.Delay(1000, cancellationToken);
                    continue;
                }

                var finalEx = new LogDuckException(
                    $"Request failed with status {(int)response.StatusCode} after {maxAttempts} attempts",
                    response.StatusCode, responseBody);
                if (_options.ThrowOnError) throw finalEx;
                LogWarning($"LogDuck event failed after {maxAttempts} attempts", finalEx);
                return null;
            }
            catch (LogDuckException)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                if (attempt < maxAttempts)
                {
                    LogWarning($"LogDuck request failed ({ex.GetType().Name}), retrying...");
                    await Task.Delay(1000, cancellationToken);
                    continue;
                }

                var finalEx = new LogDuckException(
                    $"{ex.Message} (after {maxAttempts} attempts)", HttpStatusCode.ServiceUnavailable, null, ex);
                if (_options.ThrowOnError) throw finalEx;
                LogWarning($"LogDuck event failed after {maxAttempts} attempts: {ex.Message}", finalEx);
                return null;
            }
            catch (Exception ex)
            {
                var wrappedEx = new LogDuckException(ex.Message, HttpStatusCode.InternalServerError, null, ex);
                if (_options.ThrowOnError) throw wrappedEx;
                LogWarning($"LogDuck event failed: {ex.Message}", wrappedEx);
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// How long the server asked us to wait, from the Retry-After header. Handles both forms the
    /// spec allows: delta-seconds and an HTTP-date.
    /// </summary>
    private static TimeSpan GetRetryAfter(HttpResponseMessage response)
    {
        // The server rate-limits in fixed one-minute windows, so a missing or unparseable header
        // can't be worse than a full window. Assume the maximum rather than retrying immediately
        // and adding load to a server that just told us to back off.
        var fallback = TimeSpan.FromSeconds(60);

        var header = response.Headers.RetryAfter;
        if (header is null) return fallback;

        if (header.Delta is { } delta)
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;

        if (header.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return fallback;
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
            Debug.WriteLine($"[LogDuck Warning] {message}");
            if (exception != null)
                Debug.WriteLine($"[LogDuck Exception] {exception}");
        }
    }

    /// <summary>
    /// Internal payload that includes Source from config.
    /// </summary>
    private class EventPayload
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("source")]
        public string Source { get; set; } = string.Empty;

        [JsonPropertyName("subject")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Subject { get; set; }

        [JsonPropertyName("sessionid")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SessionId { get; set; }

        [JsonPropertyName("message")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Message { get; set; }

        [JsonPropertyName("time")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTimeOffset? Time { get; set; }

        [JsonPropertyName("data")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, object?>? Data { get; set; }

        [JsonPropertyName("emoji")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Emoji { get; set; }
    }
}
