using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LogDuck;

/// <summary>
/// Client for sending events to the LogDuck API.
/// </summary>
public partial class LogDuckClient : ILogDuckClient
{
    /// <summary>The server's limit on <c>data</c>, as compact UTF-8 JSON.</summary>
    internal const int MaxDataBytes = 56 * 1024;

    /// <summary>The server's limit on a whole request body; anything larger is answered 413.</summary>
    internal const int MaxBodyBytes = 64 * 1024;

    /// <summary>The error code the server sends with a 429 when the project's monthly cap is reached.</summary>
    internal const string EventCapExceeded = "EVENT_CAP_EXCEEDED";

    /// <summary>The server's code for an oversized body, also set on the client's own refusal.</summary>
    internal const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";

    private static readonly TimeSpan TransientRetryDelay = TimeSpan.FromSeconds(1);

    private const int MaxUserIdLength = 128;
    private const string DefaultUserIdTooLong = "UserId in the options exceeds 128 characters";
    private const string TypeInvalid =
        "Type may contain only letters, digits, underscores and dots, and must start with a letter";

    // The server's rules. \z rather than $, which would let a trailing newline through.
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_.]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex TypePattern();

    [GeneratedRegex(@"^[A-Za-z]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CountryPattern();

    // A name made only of these looks empty, so the server refuses it.
    [GeneratedRegex(@"[^\s\u200B-\u200D\u2060\uFEFF]", RegexOptions.CultureInvariant)]
    private static partial Regex VisibleCharacter();

    private const string ApiKeyInvalid = "API key is invalid: it contains a control character";
    private const string BaseUrlInvalid = "BaseUrl must be an absolute https URL (plain http only for localhost)";

    private readonly HttpClient _httpClient;
    private readonly LogDuckOptions _options;
    private readonly ILogger<LogDuckClient>? _logger;
    private readonly string _userAgent;
    private readonly string _apiKey;
    private readonly Uri? _eventsUri;

    // The relaxed encoder writes non-ASCII text as UTF-8 rather than \uXXXX escapes. The body is
    // never embedded in HTML, and the escapes would inflate it up to sixfold against a server
    // that caps it in bytes, so the size checked here is close to the size the server measures.
    // It still escapes characters outside the BMP (most emoji), which can only overcount.
    // Doubles are written as JavaScript writes them (1E+20 would be 100000000000000000000 there),
    // because the server re-serialises data with JSON.stringify before measuring it.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsNumberConverter.Double(), new JsNumberConverter.Single() }
    };

    /// <summary>
    /// Creates a new LogDuckClient instance.
    /// </summary>
    /// <remarks>
    /// The HttpClient is used as it is: the URL, timeout and headers are set on each request, never
    /// on the client, so one HttpClient can be shared with other code or with other LogDuck clients.
    /// Its own <see cref="HttpClient.Timeout"/> still applies, so give it one no shorter than
    /// <see cref="LogDuckOptions.Timeout"/>; <c>AddLogDuck</c> does that for the client it registers.
    /// </remarks>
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
        _eventsUri = ResolveEventsUri(_options.BaseUrl);
        // A key read from a secret file usually ends in a newline, which would end the header early.
        _apiKey = (_options.ApiKey ?? string.Empty).Trim();

        if (ApiKeyProblem() is { } keyProblem)
            LogWarning($"LogDuck {keyProblem} - all requests will fail");

        if (string.IsNullOrEmpty(_options.Source))
            LogWarning("LogDuck Source is not configured - all requests will fail");

        if (_eventsUri is null)
            LogWarning($"LogDuck {BaseUrlInvalid} - all requests will fail");

        if (HttpClientTimeoutProblem() is { } timeoutProblem)
            LogWarning($"LogDuck {timeoutProblem}");
    }

    /// <inheritdoc />
    public bool ValidateConfiguration()
    {
        var isValid = true;

        if (ApiKeyProblem() is { } keyProblem)
        {
            LogWarning($"LogDuck validation failed: {keyProblem}");
            isValid = false;
        }
        else if (!_apiKey.StartsWith("ld_"))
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

        if (_options.UserId?.Length > MaxUserIdLength)
        {
            LogWarning($"LogDuck validation failed: {DefaultUserIdTooLong}");
            isValid = false;
        }

        if (_eventsUri is null)
        {
            LogWarning($"LogDuck validation failed: {BaseUrlInvalid}");
            isValid = false;
        }

        // Not invalid, since the send still works, but it is cut short sooner than configured.
        if (HttpClientTimeoutProblem() is { } timeoutProblem)
            LogWarning($"LogDuck {timeoutProblem}");

        return isValid;
    }

    /// <summary>
    /// What is wrong with the API key, or null. The message never contains the key itself.
    /// </summary>
    private string? ApiKeyProblem()
    {
        if (_apiKey.Length == 0)
            return "API key is not configured";
        if (_apiKey.Any(char.IsControl))
            return ApiKeyInvalid;
        return null;
    }

    /// <summary>
    /// HttpClient.Timeout applies to every request on top of Options.Timeout, and the client
    /// cannot override it per request, so a shorter one would silently cap the configured limit.
    /// </summary>
    private string? HttpClientTimeoutProblem()
    {
        var httpTimeout = AsLimit(_httpClient.Timeout);
        if (httpTimeout is not { } limit)
            return null;
        if (AsLimit(_options.Timeout) is { } configured && configured <= limit)
            return null;
        return $"HttpClient.Timeout ({limit.TotalSeconds:0.#}s) is shorter than LogDuckOptions.Timeout and caps every attempt; " +
               "set the HttpClient's Timeout to Timeout.InfiniteTimeSpan";
    }

    /// <inheritdoc />
    public async Task<LogDuckResponse?> SendEventAsync(LogDuckEvent logEvent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (body, problem) = Prepare(logEvent);
        if (problem != null)
            return Fail(problem);

        return await SendWithRetryAsync(_eventsUri!, body!, Guid.NewGuid().ToString(), cancellationToken);
    }

    /// <summary>
    /// Validates and serialises the event. Every problem with the input, a serialiser failure
    /// included, comes back as an error rather than an exception, so it takes the same path as a
    /// server refusal and honours ThrowOnError.
    /// </summary>
    private (byte[]? Body, LogDuckException? Problem) Prepare(LogDuckEvent? logEvent)
    {
        if (logEvent is null)
            return Invalid("Event is required");

        var validationError = ValidateEvent(logEvent);
        if (validationError != null)
            return Invalid(validationError);

        try
        {
            if (logEvent.Data is { } data)
            {
                var dataBytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions).Length;
                if (dataBytes > MaxDataBytes)
                    return Invalid($"Data is {dataBytes} bytes as JSON; the limit is {MaxDataBytes}");
            }

            var body = JsonSerializer.SerializeToUtf8Bytes(BuildPayload(logEvent), JsonOptions);
            if (body.Length > MaxBodyBytes)
            {
                return (null, new LogDuckException(
                    $"Event is {body.Length} bytes as JSON; the limit is {MaxBodyBytes}",
                    HttpStatusCode.RequestEntityTooLarge) { Code = PayloadTooLarge });
            }

            return (body, null);
        }
        catch (Exception ex)
        {
            // Data holds arbitrary caller objects: a cycle, an unsupported type or a throwing
            // getter all land here.
            return (null, new LogDuckException(
                $"Data could not be serialised as JSON: {ex.Message}", HttpStatusCode.BadRequest, null, ex));
        }

        static (byte[]?, LogDuckException?) Invalid(string message) =>
            (null, new LogDuckException(message, HttpStatusCode.BadRequest));
    }

    private string? ValidateEvent(LogDuckEvent logEvent)
    {
        if (ApiKeyProblem() is { } keyProblem)
            return keyProblem;
        if (string.IsNullOrWhiteSpace(logEvent.Type))
            return "Type is required";
        if (logEvent.Type.Length > 100)
            return "Type exceeds 100 characters";
        if (!TypePattern().IsMatch(logEvent.Type))
            return TypeInvalid;
        if (string.IsNullOrEmpty(_options.Source))
            return "Source is not configured";
        if (_options.Source.Length > 200)
            return "Source exceeds 200 characters";
        if (_eventsUri is null)
            return BaseUrlInvalid;
        if (logEvent.Subject?.Length > 500)
            return "Subject exceeds 500 characters";
        if (logEvent.SessionId?.Length > 256)
            return "SessionId exceeds 256 characters";
        if (logEvent.Message?.Length > 500)
            return "Message exceeds 500 characters";
        if (logEvent.Emoji?.Length > 10)
            return "Emoji exceeds 10 characters";
        if (logEvent.UserId?.Length > MaxUserIdLength)
            return $"UserId exceeds {MaxUserIdLength} characters";
        if (logEvent.UserId is null && _options.UserId?.Length > MaxUserIdLength)
            return DefaultUserIdTooLong;

        return LocationProblem(logEvent);
    }

    /// <summary>What is wrong with where the event says its user is, or null.</summary>
    private static string? LocationProblem(LogDuckEvent logEvent)
    {
        // The format is left to the server: .NET's own parser accepts forms the server refuses.
        if (logEvent.UserIp is { } ip && string.IsNullOrWhiteSpace(ip))
            return "UserIp must not be blank; leave it null instead";
        if (logEvent.UserCountry is { } country && !CountryPattern().IsMatch(country))
            return "UserCountry must be a two-letter ISO 3166-1 code, e.g. \"NO\"";
        if (PlaceNameProblem(nameof(logEvent.UserRegion), logEvent.UserRegion) is { } region)
            return region;
        if (PlaceNameProblem(nameof(logEvent.UserCity), logEvent.UserCity) is { } city)
            return city;
        if (logEvent.UserCountry is null && (logEvent.UserRegion ?? logEvent.UserCity) is not null)
            return $"UserCountry is required with {(logEvent.UserCity is null ? "UserRegion" : "UserCity")}";
        if (logEvent.UserLatitude is null != logEvent.UserLongitude is null)
            return "UserLatitude and UserLongitude must be set together";
        // Written so that NaN fails too.
        if (logEvent.UserLatitude is { } latitude && !(Math.Abs(latitude) <= 90))
            return "UserLatitude must be between -90 and 90";
        if (logEvent.UserLongitude is { } longitude && !(Math.Abs(longitude) <= 180))
            return "UserLongitude must be between -180 and 180";

        return null;

        static string? PlaceNameProblem(string field, string? name)
        {
            if (name is null)
                return null;
            if (!VisibleCharacter().IsMatch(name))
                return $"{field} must not be blank; leave it null instead";
            return name.Trim().Length > 100 ? $"{field} exceeds 100 characters" : null;
        }
    }

    /// <summary>
    /// Two decimals, about 1 km: what the server keeps. Rounding here means an exact position never
    /// leaves the process. A string because CloudEvents has no decimal type.
    /// </summary>
    private static string? Coordinate(double? degrees) => degrees?.ToString("F2", CultureInfo.InvariantCulture);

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
            Emoji = logEvent.Emoji,
            // Null falls back to the default; empty is how an event says it has no user.
            UserId = (logEvent.UserId ?? _options.UserId) is { Length: > 0 } userId ? userId : null,
            UserIp = logEvent.UserIp,
            UserCountry = logEvent.UserCountry,
            UserRegion = logEvent.UserRegion,
            UserCity = logEvent.UserCity,
            UserLatitude = Coordinate(logEvent.UserLatitude),
            UserLongitude = Coordinate(logEvent.UserLongitude)
        };
    }

    /// <summary>
    /// Sends with at most one retry, inside a total budget of Timeout + MaxRetryDelay. Each
    /// attempt is limited to Timeout and to what is left of the budget; a retry happens only when
    /// its wait ends before the budget does.
    /// </summary>
    private async Task<LogDuckResponse?> SendWithRetryAsync(
        Uri uri, byte[] body, string idempotencyKey, CancellationToken cancellationToken)
    {
        var maxAttempts = _options.RetryEnabled ? 2 : 1;
        var attemptTimeout = AsLimit(_options.Timeout);
        var budget = attemptTimeout is { } t ? t + Max(_options.MaxRetryDelay, TimeSpan.Zero) : (TimeSpan?)null;
        var started = Stopwatch.GetTimestamp();

        // A wait fits when it ends before the budget does, leaving the next attempt some time.
        bool Fits(TimeSpan wait) =>
            budget is not { } total || Stopwatch.GetElapsedTime(started) + wait < total;

        using var deadline = new CancellationTokenSource();
        if (budget is { } b && AsLimit(b) is { } limit)
            deadline.CancelAfter(limit);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        for (var attempt = 1; ; attempt++)
        {
            var outcome = await AttemptAsync(uri, body, idempotencyKey, attemptTimeout, linked.Token, cancellationToken);
            var canRetry = attempt < maxAttempts;

            if (outcome.Unexpected is { } unexpected)
                return Fail(new LogDuckException(unexpected.Message, HttpStatusCode.InternalServerError, null, unexpected));

            if (outcome.Transport is { } transport)
            {
                var reason = transport is OperationCanceledException ? "Request timed out" : transport.Message;
                if (canRetry && Fits(TransientRetryDelay))
                {
                    LogWarning($"LogDuck request failed ({reason}), retrying...");
                    await Task.Delay(TransientRetryDelay, cancellationToken);
                    continue;
                }

                return Fail(new LogDuckException(
                    $"{reason} (after {Attempts(attempt)})", HttpStatusCode.ServiceUnavailable, null, transport));
            }

            var status = outcome.Status;
            var responseBody = outcome.Body;

            if ((int)status is >= 200 and < 300)
            {
                LogDuckResponse? result = null;
                try { result = JsonSerializer.Deserialize<LogDuckResponse>(responseBody, JsonOptions); }
                catch (JsonException) { }

                return result ?? Fail(new LogDuckException("Failed to deserialize response", status, responseBody));
            }

            var error = ServerError.Parse(responseBody);

            if ((int)status == 429)
            {
                // The monthly cap clears only when the billing cycle does: no retry, no wait, and
                // no invented Retry-After when the server sent none.
                if (error.Code == EventCapExceeded)
                {
                    return Fail(new LogDuckException(EventCapMessage(error.ResetsAt, outcome.RetryAfter), status, responseBody)
                    {
                        Code = error.Code,
                        RetryAfter = outcome.RetryAfter
                    });
                }

                // The rate limiter runs in fixed one-minute windows, so a missing header can't
                // mean more than a full one; retrying at once would add load to a server that just
                // asked us to back off.
                var retryAfter = outcome.RetryAfter ?? TimeSpan.FromSeconds(60);
                if (canRetry && retryAfter <= _options.MaxRetryDelay && Fits(retryAfter))
                {
                    LogWarning($"LogDuck rate limited, retrying in {retryAfter.TotalSeconds:0.#}s...");
                    await Task.Delay(retryAfter, cancellationToken);
                    continue;
                }

                // Out of attempts, or the wait is longer than the caller should be blocked for.
                // RetryAfter lets the app queue the event rather than lose it.
                return Fail(new LogDuckException(
                    $"{error.Message ?? "Rate limit exceeded"}. Retry after {retryAfter.TotalSeconds:0.#}s.",
                    status, responseBody)
                {
                    Code = error.Code,
                    RetryAfter = retryAfter
                });
            }

            // Any other 4xx fails identically the second time, and a 1xx or 3xx that reaches
            // here (redirects are followed by the handler, when it is allowed to) is not transient.
            if ((int)status < 500)
            {
                var message = error.Message ?? status switch
                {
                    HttpStatusCode.Unauthorized => "API key missing, invalid, expired or revoked",
                    HttpStatusCode.Forbidden => "Refused: the project or environment is archived, or this key does not allow this origin",
                    HttpStatusCode.BadRequest => "Validation error",
                    HttpStatusCode.RequestEntityTooLarge => "Payload too large",
                    _ => $"Request failed with status {(int)status}"
                };
                return Fail(new LogDuckException(message, status, responseBody) { Code = error.Code });
            }

            if (canRetry && Fits(TransientRetryDelay))
            {
                LogWarning($"LogDuck request failed with status {(int)status}, retrying...");
                await Task.Delay(TransientRetryDelay, cancellationToken);
                continue;
            }

            return Fail(new LogDuckException(
                $"Request failed with status {(int)status} after {Attempts(attempt)}", status, responseBody)
            {
                Code = error.Code
            });
        }
    }

    private async Task<AttemptOutcome> AttemptAsync(
        Uri uri, byte[] body, string idempotencyKey, TimeSpan? attemptTimeout,
        CancellationToken sendToken, CancellationToken callerToken)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(sendToken);
        if (attemptTimeout is { } timeout)
            attempt.CancelAfter(timeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri);
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            // Per request, never on DefaultRequestHeaders: those belong to whoever owns the
            // HttpClient, and a second client on the same one would append a second key.
            request.Headers.TryAddWithoutValidation("X-API-Key", _apiKey);
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);

            using var response = await _httpClient.SendAsync(request, attempt.Token);
            var responseBody = await response.Content.ReadAsStringAsync(attempt.Token);
            return new AttemptOutcome(response.StatusCode, responseBody, GetRetryAfter(response), null, null);
        }
        catch (OperationCanceledException ex) when (callerToken.IsCancellationRequested)
        {
            // The caller's own cancellation is not a failure to report: it propagates as itself.
            throw new OperationCanceledException(ex.Message, ex, callerToken);
        }
        // A DelegatingHandler or a streamed read can surface a reset as IOException (HttpIOException
        // included) or SocketException rather than HttpRequestException; all are network failures.
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                                       or IOException or System.Net.Sockets.SocketException)
        {
            return new AttemptOutcome(default, string.Empty, null, ex, null);
        }
        catch (Exception ex)
        {
            return new AttemptOutcome(default, string.Empty, null, null, ex);
        }
    }

    private LogDuckResponse? Fail(LogDuckException exception)
    {
        if (_options.ThrowOnError)
            throw exception;

        LogWarning($"LogDuck event failed: {exception.Message}", exception);
        return null;
    }

    private static string EventCapMessage(string? resetsAt, TimeSpan? retryAfter)
    {
        var when = resetsAt
            ?? (retryAfter is { } wait
                ? (DateTimeOffset.UtcNow + wait).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                : null);
        return when is null
            ? "Monthly event cap reached for this project; it resets with the billing cycle"
            : $"Monthly event cap reached for this project; resets at {when}";
    }

    private static string Attempts(int count) => count == 1 ? "1 attempt" : $"{count} attempts";

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <summary>A usable timer length, or null for none (infinite, non-positive, or too long for a timer).</summary>
    private static TimeSpan? AsLimit(TimeSpan value) =>
        value > TimeSpan.Zero && value.TotalMilliseconds < int.MaxValue ? value : null;

    /// <summary>
    /// The events endpoint, or null when BaseUrl is not an absolute https URL with a host. Plain
    /// http would put the API key on the wire unencrypted, so it is allowed for loopback only.
    /// </summary>
    private static Uri? ResolveEventsUri(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)
            || !Uri.TryCreate($"{baseUrl.Trim().TrimEnd('/')}/v1/events", UriKind.Absolute, out var uri)
            || string.IsNullOrEmpty(uri.Host))
            return null;

        if (uri.Scheme == Uri.UriSchemeHttps)
            return uri;
        return uri.Scheme == Uri.UriSchemeHttp && uri.Host.ToLowerInvariant() is "localhost" or "127.0.0.1" or "[::1]"
            ? uri
            : null;
    }

    /// <summary>
    /// How long the server asked us to wait, from the Retry-After header, or null when it sent
    /// none. Handles both forms the spec allows: delta-seconds and an HTTP-date.
    /// </summary>
    private static TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;

        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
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

    private readonly record struct AttemptOutcome(
        HttpStatusCode Status, string Body, TimeSpan? RetryAfter, Exception? Transport, Exception? Unexpected);

    /// <summary>
    /// The server's error body, <c>{"error":{"code","message","details"}}</c>. Anything else,
    /// including a body that is not JSON (a proxy's HTML page), yields no fields.
    /// </summary>
    private readonly record struct ServerError(string? Code, string? Message, string? ResetsAt)
    {
        public static ServerError Parse(string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object
                    || !doc.RootElement.TryGetProperty("error", out var error)
                    || error.ValueKind != JsonValueKind.Object)
                    return default;

                string? resetsAt = null;
                if (error.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object)
                    resetsAt = Text(details, "resetsAt");

                return new ServerError(Text(error, "code"), Text(error, "message"), resetsAt);
            }
            catch (JsonException)
            {
                return default;
            }

            static string? Text(JsonElement element, string name) =>
                element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()
                    : null;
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

        [JsonPropertyName("userid")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserId { get; set; }

        [JsonPropertyName("userip")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserIp { get; set; }

        [JsonPropertyName("usercountry")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserCountry { get; set; }

        [JsonPropertyName("userregion")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserRegion { get; set; }

        [JsonPropertyName("usercity")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserCity { get; set; }

        [JsonPropertyName("userlat")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserLatitude { get; set; }

        [JsonPropertyName("userlon")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserLongitude { get; set; }
    }
}
