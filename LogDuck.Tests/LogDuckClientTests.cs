using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Xunit;

namespace LogDuck.Tests;

public class LogDuckClientTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static LogDuckClient CreateClient(
        HttpMessageHandler handler,
        Action<LogDuckOptions>? configureOptions = null)
    {
        var options = new LogDuckOptions
        {
            ApiKey = "ld_test_key",
            Source = "test-service"
        };
        configureOptions?.Invoke(options);

        var httpClient = new HttpClient(handler);
        return new LogDuckClient(httpClient, Options.Create(options));
    }

    private static MockHttpHandler CreateMockHandler(HttpStatusCode statusCode, object? responseBody = null)
    {
        var body = responseBody != null
            ? JsonSerializer.Serialize(responseBody, JsonOptions)
            : "{}";
        return new MockHttpHandler(statusCode, body);
    }

    /// <summary>
    /// The wire names are the contract, and they are not the C# property names.
    /// A CloudEvents extension attribute must be lowercase alphanumeric, so
    /// SessionId serializes as "sessionid". Renaming the property is harmless;
    /// changing the JsonPropertyName silently drops the field, because the
    /// server ignores what it does not recognise.
    /// </summary>
    [Fact]
    public async Task SendEventAsync_SerializesCloudEventsWireNames()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK, new { success = true, eventId = "e1" });
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent
        {
            Type = "order.placed",
            Subject = "order_9127",
            SessionId = "sess_8f21c",
            Message = "Order placed on the Pro plan",
            Emoji = "\U0001F6D2",
            Data = new Dictionary<string, object?> { ["total"] = 4999 }
        });

        var body = handler.LastRequestBody!;
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        Assert.Equal("order.placed", root.GetProperty("type").GetString());
        Assert.Equal("test-service", root.GetProperty("source").GetString());
        Assert.Equal("order_9127", root.GetProperty("subject").GetString());
        Assert.Equal("sess_8f21c", root.GetProperty("sessionid").GetString());
        Assert.Equal("Order placed on the Pro plan", root.GetProperty("message").GetString());

        // The camelCase name must not appear - the server would discard it.
        Assert.False(root.TryGetProperty("sessionId", out _));
        // metadata is server-derived now and must never be sent.
        Assert.False(root.TryGetProperty("metadata", out _));
    }

    [Fact]
    public async Task SendEventAsync_OmitsMessageWhenNotSet()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK, new { success = true, eventId = "e1" });
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent { Type = "order.placed" });

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(doc.RootElement.TryGetProperty("message", out _));
        Assert.False(doc.RootElement.TryGetProperty("sessionid", out _));
    }

    [Fact]
    public async Task SendEventAsync_RejectsOverlongMessage()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent
        {
            Type = "order.placed",
            Message = new string('x', 501)
        });

        Assert.Null(result);
        Assert.Equal(0, handler.CallCount);
    }


    #region Validation Tests

    [Fact]
    public async Task SendEventAsync_MissingType_ReturnsNull()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "" });

        Assert.Null(result);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_MissingType_ThrowsWhenConfigured()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => client.SendEventAsync(new LogDuckEvent { Type = "" }));

        Assert.Contains("Type is required", ex.Message);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_TypeTooLong_ReturnsNull()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = new string('a', 101) });

        Assert.Null(result);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_SubjectTooLong_ReturnsNull()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent
        {
            Type = "test.event",
            Subject = new string('a', 501)
        });

        Assert.Null(result);
    }

    [Fact]
    public async Task SendEventAsync_SessionIdTooLong_ReturnsNull()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent
        {
            Type = "test.event",
            SessionId = new string('a', 257)
        });

        Assert.Null(result);
    }

    [Fact]
    public async Task SendEventAsync_EmojiTooLong_ReturnsNull()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent
        {
            Type = "test.event",
            Emoji = new string('a', 33)
        });

        Assert.Null(result);
    }

    [Fact]
    public async Task SendEventAsync_MissingSource_ReturnsNull()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler, o => o.Source = "");

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Null(result);
        Assert.Equal(0, handler.CallCount);
    }

    #endregion

    #region Serialization Tests

    [Fact]
    public async Task SendEventAsync_UsesSourceFromConfig()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK, new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow });
        var client = CreateClient(handler, o => o.Source = "my-backend");

        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Equal(1, handler.CallCount);
        var body = handler.LastRequestBody!;
        Assert.Contains("\"source\":\"my-backend\"", body);
    }

    [Fact]
    public async Task SendEventAsync_SerializesCorrectly()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK, new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow });
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent
        {
            Type = "user.signup",
            Subject = "New user registered",
            Data = new Dictionary<string, object?> { ["email"] = "test@example.com" }
        });

        var body = handler.LastRequestBody!;
        Assert.Contains("\"type\":\"user.signup\"", body);
        Assert.Contains("\"source\":\"test-service\"", body);
        Assert.Contains("\"subject\":\"New user registered\"", body);
        Assert.Contains("\"email\"", body);
    }

    [Fact]
    public async Task SendEventAsync_OmitsNullFields()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK, new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow });
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        var body = handler.LastRequestBody!;
        Assert.DoesNotContain("\"subject\"", body);
        Assert.DoesNotContain("\"sessionId\"", body);
        Assert.DoesNotContain("\"data\"", body);
        Assert.DoesNotContain("\"metadata\"", body);
        Assert.DoesNotContain("\"emoji\"", body);
    }

    #endregion

    #region Retry Tests

    [Fact]
    public async Task SendEventAsync_RetriesOn500()
    {
        var handler = new SequentialMockHandler(
            (HttpStatusCode.InternalServerError, "{\"error\":\"server error\"}"),
            (HttpStatusCode.OK, JsonSerializer.Serialize(new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow }, JsonOptions))
        );
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_NoRetryOn400()
    {
        var handler = new SequentialMockHandler(
            (HttpStatusCode.BadRequest, "{\"error\":\"bad request\"}")
        );
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Null(result);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_NoRetryWhenDisabled()
    {
        var handler = new SequentialMockHandler(
            (HttpStatusCode.InternalServerError, "{\"error\":\"server error\"}")
        );
        var client = CreateClient(handler, o => o.RetryEnabled = false);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Null(result);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_RetriesOnHttpRequestException()
    {
        var handler = new ExceptionThenSuccessHandler(
            new HttpRequestException("Connection refused"),
            JsonSerializer.Serialize(new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow }, JsonOptions)
        );
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.NotNull(result);
        Assert.Equal(2, handler.CallCount);
    }

    #endregion

    #region Rate Limit (429) Tests

    // Before this, 429 fell into the blanket "4xx = client error, don't retry" branch: the event
    // was dropped, Retry-After was never read, and the caller got null.
    [Fact]
    public async Task SendEventAsync_RetriesAfterRateLimit_AndSucceeds()
    {
        var successBody = JsonSerializer.Serialize(
            new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow }, JsonOptions);
        var handler = new RateLimitThenSuccessHandler("1", successBody);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.NotNull(result);
        Assert.True(result!.Success);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_RateLimitRetryHonorsRetryAfter()
    {
        var successBody = JsonSerializer.Serialize(
            new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow }, JsonOptions);
        var handler = new RateLimitThenSuccessHandler("2", successBody);
        var client = CreateClient(handler);

        var started = DateTimeOffset.UtcNow;
        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });
        var elapsed = DateTimeOffset.UtcNow - started;

        // Waited roughly the 2s the server asked for, not the 1s used for 5xx retries.
        Assert.True(elapsed >= TimeSpan.FromSeconds(1.5), $"waited only {elapsed.TotalSeconds:0.##}s");
        Assert.Equal(2, handler.CallCount);
    }

    // A logging SDK must not block its caller for a full rate-limit window. Beyond MaxRetryDelay it
    // gives up immediately and hands back RetryAfter so the app can queue the event.
    [Fact]
    public async Task SendEventAsync_DoesNotWaitLongerThanMaxRetryDelay()
    {
        var handler = new AlwaysRateLimitedHandler("60");
        var client = CreateClient(handler, o =>
        {
            o.MaxRetryDelay = TimeSpan.FromSeconds(2);
            o.ThrowOnError = true;
        });

        var started = DateTimeOffset.UtcNow;
        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => client.SendEventAsync(new LogDuckEvent { Type = "test.event" }));
        var elapsed = DateTimeOffset.UtcNow - started;

        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"blocked for {elapsed.TotalSeconds:0.##}s");
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(TimeSpan.FromSeconds(60), ex.RetryAfter);
    }

    [Fact]
    public async Task SendEventAsync_ExposesRetryAfterWhenStillLimited()
    {
        var handler = new AlwaysRateLimitedHandler("3");
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => client.SendEventAsync(new LogDuckEvent { Type = "test.event" }));

        Assert.Equal((HttpStatusCode)429, ex.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(3), ex.RetryAfter);
        Assert.Equal(2, handler.CallCount); // retried once, still limited
    }

    [Fact]
    public async Task SendEventAsync_RateLimitReturnsNullWhenNotThrowing()
    {
        var handler = new AlwaysRateLimitedHandler("3");
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Null(result);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task SendEventAsync_NoRateLimitRetryWhenRetryDisabled()
    {
        var handler = new AlwaysRateLimitedHandler("1");
        var client = CreateClient(handler, o => o.RetryEnabled = false);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Null(result);
        Assert.Equal(1, handler.CallCount);
    }

    // A missing header must not mean "retry immediately" — that would hammer a server that just
    // asked us to back off. Assume a full window instead.
    [Fact]
    public async Task SendEventAsync_MissingRetryAfterAssumesFullWindow()
    {
        var handler = new AlwaysRateLimitedHandler(retryAfter: null);
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => client.SendEventAsync(new LogDuckEvent { Type = "test.event" }));

        Assert.Equal(TimeSpan.FromSeconds(60), ex.RetryAfter);
        Assert.Equal(1, handler.CallCount); // 60s > default MaxRetryDelay, so no retry
    }

    [Fact]
    public async Task SendEventAsync_RateLimitRetryReusesIdempotencyKey()
    {
        var successBody = JsonSerializer.Serialize(
            new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow }, JsonOptions);
        var handler = new RecordingRateLimitHandler("1", successBody);
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Equal(2, handler.CallCount);
        Assert.Equal(handler.Keys[0], handler.Keys[1]);
    }

    #endregion

    #region Idempotency Tests

    [Fact]
    public async Task SendEventAsync_SameIdempotencyKeyOnRetry()
    {
        var handler = new SequentialMockHandler(
            (HttpStatusCode.InternalServerError, "{\"error\":\"server error\"}"),
            (HttpStatusCode.OK, JsonSerializer.Serialize(new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow }, JsonOptions))
        );
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Equal(2, handler.CallCount);
        var key1 = handler.GetRequestHeader(0, "Idempotency-Key");
        var key2 = handler.GetRequestHeader(1, "Idempotency-Key");
        Assert.NotNull(key1);
        Assert.NotNull(key2);
        Assert.Equal(key1, key2);
    }

    [Fact]
    public async Task SendEventAsync_DifferentIdempotencyKeyPerCall()
    {
        var response = JsonSerializer.Serialize(new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow }, JsonOptions);
        var handler = new SequentialMockHandler(
            (HttpStatusCode.OK, response),
            (HttpStatusCode.OK, response)
        );
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });
        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        var key1 = handler.GetRequestHeader(0, "Idempotency-Key");
        var key2 = handler.GetRequestHeader(1, "Idempotency-Key");
        Assert.NotEqual(key1, key2);
    }

    #endregion

    #region Error Handling Tests

    [Fact]
    public async Task SendEventAsync_ThrowOnError_ThrowsOnServerError()
    {
        var handler = new SequentialMockHandler(
            (HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}"),
            (HttpStatusCode.InternalServerError, "{\"error\":\"boom again\"}")
        );
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => client.SendEventAsync(new LogDuckEvent { Type = "test.event" }));

        Assert.Contains("after 2 attempts", ex.Message);
    }

    [Fact]
    public async Task SendEventAsync_ThrowOnError_ThrowsOn401()
    {
        var handler = CreateMockHandler(HttpStatusCode.Unauthorized, new { error = "unauthorized" });
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => client.SendEventAsync(new LogDuckEvent { Type = "test.event" }));

        // The body is not LogDuck's error JSON, so the default text stands in for the server's.
        Assert.Equal("API key missing, invalid, expired or revoked", ex.Message);
        Assert.Null(ex.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task SendEventAsync_SilentMode_ReturnsNullOn401()
    {
        var handler = CreateMockHandler(HttpStatusCode.Unauthorized);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.Null(result);
    }

    [Fact]
    public async Task SendEventAsync_Success_ReturnsResponse()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK, new { success = true, eventId = "evt_abc123", time = DateTimeOffset.UtcNow });
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("evt_abc123", result.EventId);
    }

    #endregion

    #region ValidateConfiguration Tests

    [Fact]
    public void ValidateConfiguration_ValidConfig_ReturnsTrue()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler);

        Assert.True(client.ValidateConfiguration());
    }

    [Fact]
    public void ValidateConfiguration_MissingApiKey_ReturnsFalse()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler, o => o.ApiKey = "");

        Assert.False(client.ValidateConfiguration());
    }

    [Fact]
    public void ValidateConfiguration_InvalidApiKeyPrefix_ReturnsFalse()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler, o => o.ApiKey = "invalid_key");

        Assert.False(client.ValidateConfiguration());
    }

    [Fact]
    public void ValidateConfiguration_MissingSource_ReturnsFalse()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler, o => o.Source = "");

        Assert.False(client.ValidateConfiguration());
    }

    [Fact]
    public void ValidateConfiguration_SourceTooLong_ReturnsFalse()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK);
        var client = CreateClient(handler, o => o.Source = new string('a', 201));

        Assert.False(client.ValidateConfiguration());
    }

    #endregion

    #region User-Agent Test

    [Fact]
    public async Task SendEventAsync_IncludesUserAgentHeader()
    {
        var handler = CreateMockHandler(HttpStatusCode.OK, new { success = true, eventId = "evt_1", time = DateTimeOffset.UtcNow });
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent { Type = "test.event" });

        var userAgent = handler.LastRequest?.Headers.UserAgent.ToString();
        Assert.NotNull(userAgent);
        Assert.StartsWith("LogDuck-DotNet/", userAgent);
    }

    #endregion
}

/// <summary>
/// Mock handler that always returns the same response.
/// </summary>
public class MockHttpHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _statusCode;
    private readonly string _responseBody;

    public int CallCount { get; private set; }
    public string? LastRequestBody { get; private set; }
    public HttpRequestMessage? LastRequest { get; private set; }

    public MockHttpHandler(HttpStatusCode statusCode, string responseBody)
    {
        _statusCode = statusCode;
        _responseBody = responseBody;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        LastRequest = request;
        if (request.Content != null)
            LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken);

        return new HttpResponseMessage(_statusCode)
        {
            Content = new StringContent(_responseBody, System.Text.Encoding.UTF8, "application/json")
        };
    }
}

/// <summary>
/// Mock handler that returns different responses for each call.
/// </summary>
public class SequentialMockHandler : HttpMessageHandler
{
    private readonly List<(HttpStatusCode StatusCode, string Body)> _responses;
    private readonly List<HttpRequestMessage> _requests = new();

    public int CallCount => _requests.Count;

    public SequentialMockHandler(params (HttpStatusCode, string)[] responses)
    {
        _responses = responses.ToList();
    }

    public string? GetRequestHeader(int index, string headerName)
    {
        if (index >= _requests.Count) return null;
        return _requests[index].Headers.TryGetValues(headerName, out var values)
            ? values.FirstOrDefault()
            : null;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Clone the relevant headers before consuming the request
        var clone = new HttpRequestMessage(request.Method, request.RequestUri);
        foreach (var header in request.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        _requests.Add(clone);

        var index = _requests.Count - 1;
        var (statusCode, body) = index < _responses.Count
            ? _responses[index]
            : _responses[^1];

        if (request.Content != null)
            await request.Content.ReadAsStringAsync(cancellationToken);

        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
        };
    }
}

/// <summary>
/// Mock handler that throws on first call, succeeds on second.
/// </summary>
public class ExceptionThenSuccessHandler : HttpMessageHandler
{
    private readonly Exception _exception;
    private readonly string _successBody;

    public int CallCount { get; private set; }

    public ExceptionThenSuccessHandler(Exception exception, string successBody)
    {
        _exception = exception;
        _successBody = successBody;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        if (CallCount == 1)
            throw _exception;

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(_successBody, System.Text.Encoding.UTF8, "application/json")
        });
    }
}

/// <summary>
/// Mock handler that rate-limits the first call (429 + Retry-After), then succeeds.
/// </summary>
public class RateLimitThenSuccessHandler : HttpMessageHandler
{
    private readonly string? _retryAfter;
    private readonly string _successBody;

    public int CallCount { get; private set; }

    public RateLimitThenSuccessHandler(string? retryAfter, string successBody)
    {
        _retryAfter = retryAfter;
        _successBody = successBody;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;

        if (CallCount == 1)
        {
            var limited = new HttpResponseMessage((HttpStatusCode)429)
            {
                Content = new StringContent("{\"error\":\"Rate limit exceeded\"}", System.Text.Encoding.UTF8, "application/json")
            };
            if (_retryAfter != null)
                limited.Headers.TryAddWithoutValidation("Retry-After", _retryAfter);
            return Task.FromResult(limited);
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(_successBody, System.Text.Encoding.UTF8, "application/json")
        });
    }
}

/// <summary>
/// Mock handler that always rate-limits, with a configurable Retry-After.
/// </summary>
public class AlwaysRateLimitedHandler : HttpMessageHandler
{
    private readonly string? _retryAfter;

    public int CallCount { get; private set; }

    public AlwaysRateLimitedHandler(string? retryAfter)
    {
        _retryAfter = retryAfter;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;

        var response = new HttpResponseMessage((HttpStatusCode)429)
        {
            Content = new StringContent("{\"error\":\"Rate limit exceeded\"}", System.Text.Encoding.UTF8, "application/json")
        };
        if (_retryAfter != null)
            response.Headers.TryAddWithoutValidation("Retry-After", _retryAfter);

        return Task.FromResult(response);
    }
}

/// <summary>
/// Rate-limits the first call, then succeeds, recording the Idempotency-Key of every request.
/// </summary>
public class RecordingRateLimitHandler : HttpMessageHandler
{
    private readonly string _retryAfter;
    private readonly string _successBody;

    public int CallCount { get; private set; }
    public List<string?> Keys { get; } = new();

    public RecordingRateLimitHandler(string retryAfter, string successBody)
    {
        _retryAfter = retryAfter;
        _successBody = successBody;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        Keys.Add(request.Headers.TryGetValues("Idempotency-Key", out var values)
            ? values.FirstOrDefault()
            : null);

        if (CallCount == 1)
        {
            var limited = new HttpResponseMessage((HttpStatusCode)429)
            {
                Content = new StringContent("{\"error\":\"Rate limit exceeded\"}", System.Text.Encoding.UTF8, "application/json")
            };
            limited.Headers.TryAddWithoutValidation("Retry-After", _retryAfter);
            return Task.FromResult(limited);
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(_successBody, System.Text.Encoding.UTF8, "application/json")
        });
    }
}
