using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Xunit;

namespace LogDuck.Tests;

/// <summary>
/// Server error bodies, the monthly cap, client-side size limits, the never-throw rule,
/// cancellation, the overall time bound, and how the client treats the HttpClient it is given.
/// </summary>
public class LogDuckClientFailureTests
{
    private const string Success = "{\"success\":true,\"eventId\":\"evt_1\",\"time\":\"2026-12-21T10:00:00Z\"}";

    private static LogDuckClient CreateClient(HttpMessageHandler handler, Action<LogDuckOptions>? configure = null)
    {
        var options = new LogDuckOptions { ApiKey = "ld_test_key", Source = "test-service" };
        configure?.Invoke(options);
        return new LogDuckClient(new HttpClient(handler), Options.Create(options));
    }

    private static string ErrorBody(string code, string message, object? details = null) =>
        JsonSerializer.Serialize(new { error = new { code, message, details }, statusCode = 0 });

    private static LogDuckEvent Event() => new() { Type = "test.event" };

    #region Server error bodies

    [Fact]
    public async Task ServerMessageAndCodeAreUsed()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.BadRequest,
            ErrorBody("VALIDATION_ERROR", "type: Event type must be lowercase"));
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal("type: Event type must be lowercase", ex.Message);
        Assert.Equal("VALIDATION_ERROR", ex.Code);
        Assert.Equal(1, handler.CallCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "API key missing, invalid, expired or revoked")]
    [InlineData(HttpStatusCode.Forbidden, "Refused: the project or environment is archived, or this key does not allow this origin")]
    [InlineData(HttpStatusCode.BadRequest, "Validation error")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "Payload too large")]
    public async Task DefaultMessagesWhenBodyIsNotJson(HttpStatusCode status, string expected)
    {
        var handler = DelegateHandler.Respond(status, "<html>proxy error</html>");
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(expected, ex.Message);
        Assert.Null(ex.Code);
        Assert.Equal(status, ex.StatusCode);
        Assert.Equal(1, handler.CallCount); // a 4xx is never retried
    }

    [Fact]
    public async Task RateLimitCarriesServerCode()
    {
        var handler = DelegateHandler.Respond((HttpStatusCode)429,
            ErrorBody("RATE_LIMIT_ERROR", "Rate limit exceeded"), retryAfter: "45");
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal("RATE_LIMIT_ERROR", ex.Code);
        Assert.Equal(TimeSpan.FromSeconds(45), ex.RetryAfter);
    }

    #endregion

    #region Monthly event cap

    [Fact]
    public async Task EventCap_FailsAtOnce_WithServerRetryAfter()
    {
        var handler = DelegateHandler.Respond((HttpStatusCode)429,
            ErrorBody("EVENT_CAP_EXCEEDED", "Project has posted more than 2,000,000 events this billing cycle",
                new { resetsAt = "2027-01-01T00:00:00.000Z" }),
            retryAfter: "3");
        // Even a Retry-After well inside MaxRetryDelay must not be waited for: the cap clears
        // only with the billing cycle.
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var watch = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"waited {watch.Elapsed.TotalSeconds:0.##}s");
        Assert.Equal(1, handler.CallCount);
        Assert.Equal("EVENT_CAP_EXCEEDED", ex.Code);
        Assert.Equal(TimeSpan.FromSeconds(3), ex.RetryAfter);
        Assert.Equal("Monthly event cap reached for this project; resets at 2027-01-01T00:00:00.000Z", ex.Message);
    }

    [Fact]
    public async Task EventCap_WithoutRetryAfter_LeavesRetryAfterNull()
    {
        var handler = DelegateHandler.Respond((HttpStatusCode)429,
            ErrorBody("EVENT_CAP_EXCEEDED", "Project has posted more than 2,000,000 events this billing cycle"));
        var client = CreateClient(handler, o =>
        {
            o.ThrowOnError = true;
            o.MaxRetryDelay = TimeSpan.FromMinutes(5);
        });

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Null(ex.RetryAfter); // not the 60-second rate-limit fallback
        Assert.Equal(1, handler.CallCount);
        Assert.StartsWith("Monthly event cap reached for this project", ex.Message);
    }

    [Fact]
    public async Task EventCap_ReturnsNullWhenNotThrowing()
    {
        var handler = DelegateHandler.Respond((HttpStatusCode)429, ErrorBody("EVENT_CAP_EXCEEDED", "cap"));
        var client = CreateClient(handler);

        Assert.Null(await client.SendEventAsync(Event()));
        Assert.Equal(1, handler.CallCount);
    }

    #endregion

    #region Size limits

    // {"k":"…"} is eight bytes around the value.
    private static Dictionary<string, object?> DataOfBytes(int bytes) =>
        new() { ["k"] = new string('x', bytes - 8) };

    [Fact]
    public async Task Data_AtTheLimit_IsSent()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event", Data = DataOfBytes(57_344) });

        Assert.NotNull(result);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Data_OverTheLimit_IsRefusedBeforeSending()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(() =>
            client.SendEventAsync(new LogDuckEvent { Type = "test.event", Data = DataOfBytes(57_345) }));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.Code);
        Assert.Contains("57344", ex.Message);
        Assert.Equal(0, handler.CallCount);
    }

    // The server measures UTF-8 bytes. Escaping é as \u00E9 would count it as six bytes, not two,
    // and refuse data the server accepts.
    [Fact]
    public async Task Data_IsMeasuredAndSentAsUtf8()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent
        {
            Type = "test.event",
            Data = new Dictionary<string, object?> { ["k"] = new string('é', 25_000) } // 50,008 bytes
        });

        Assert.NotNull(result);
        Assert.Contains("ééé", handler.Bodies[0]);
    }

    [Fact]
    public async Task Body_OverTheLimit_IsRefusedAs413()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        // A control character is written as a six-byte escape, so fields within their character
        // limits can still push a body with maximal data over 64 KiB.
        var c = "\u0001";
        var client = CreateClient(handler, o =>
        {
            o.ThrowOnError = true;
            o.Source = string.Concat(Enumerable.Repeat(c, 200));
        });

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(new LogDuckEvent
        {
            Type = "test.event",
            Subject = string.Concat(Enumerable.Repeat(c, 500)),
            Message = string.Concat(Enumerable.Repeat(c, 500)),
            SessionId = string.Concat(Enumerable.Repeat(c, 256)),
            Data = DataOfBytes(57_344)
        }));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, ex.StatusCode);
        // The same code the server sends with its 413, so one check covers both.
        Assert.Equal("PAYLOAD_TOO_LARGE", ex.Code);
        Assert.Contains("65536", ex.Message);
        Assert.Equal(0, handler.CallCount);
    }

    #endregion

    #region Never throw with ThrowOnError off

    private static Dictionary<string, object?> CyclicData()
    {
        var data = new Dictionary<string, object?>();
        data["self"] = data;
        return data;
    }

    [Fact]
    public async Task UnserialisableData_ReturnsNull()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler);

        var result = await client.SendEventAsync(new LogDuckEvent { Type = "test.event", Data = CyclicData() });

        Assert.Null(result);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task UnserialisableData_ThrowsLogDuckExceptionWhenConfigured()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(() =>
            client.SendEventAsync(new LogDuckEvent { Type = "test.event", Data = CyclicData() }));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.NotNull(ex.InnerException);
    }

    [Fact]
    public async Task NullEvent_ReturnsNull()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler);

        Assert.Null(await client.SendEventAsync(null!));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task NullEvent_ThrowsLogDuckExceptionWhenConfigured()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(null!));

        Assert.Equal("Event is required", ex.Message);
    }

    [Fact]
    public async Task NonJsonSuccessBody_ReturnsNull()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, "not json");
        var client = CreateClient(handler);

        Assert.Null(await client.SendEventAsync(Event()));
    }

    #endregion

    #region Cancellation

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CallerCancellation_ThrowsOperationCanceled(bool throwOnError, bool retryEnabled)
    {
        var handler = DelegateHandler.Hang();
        var client = CreateClient(handler, o =>
        {
            o.ThrowOnError = throwOnError;
            o.RetryEnabled = retryEnabled;
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendEventAsync(Event(), cts.Token));

        Assert.Equal(cts.Token, ex.CancellationToken);
        Assert.Equal(1, handler.CallCount); // not retried as if it were a network failure
    }

    [Fact]
    public async Task CallerCancellation_DuringRetryWait_ThrowsOperationCanceled()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.InternalServerError, "{}");
        var client = CreateClient(handler);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)); // inside the 1s wait

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendEventAsync(Event(), cts.Token));
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task AlreadyCancelledToken_SendsNothing()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.SendEventAsync(Event(), new CancellationToken(canceled: true)));
        Assert.Equal(0, handler.CallCount);
    }

    #endregion

    #region Time limits

    [Fact]
    public async Task Timeout_IsAFailureNotACancellation()
    {
        var handler = DelegateHandler.Hang();
        var client = CreateClient(handler, o =>
        {
            o.ThrowOnError = true;
            o.RetryEnabled = false;
            o.Timeout = TimeSpan.FromMilliseconds(200);
        });

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Null(ex.StatusCode);
        Assert.Contains("timed out", ex.Message);
    }

    // A UI thread that waits for the send cannot also run its continuations.
    [Fact]
    public void BlockingOnASend_WithASynchronizationContext_Returns()
    {
        using var handler = new SlowHandler();
        var client = new LogDuckClient(new HttpClient(handler),
            Options.Create(new LogDuckOptions { ApiKey = "ld_test_key", Source = "test-service" }));
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new NeverRunsContext());
            client.SendEventAsync(Event()).GetAwaiter().GetResult();
        }) { IsBackground = true };

        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "the send never returned");
        Assert.Equal(2, handler.CallCount);
    }

    private sealed class NeverRunsContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    /// <summary>A 503, then a 200 whose body arrives late, so that every await in a send is a real one.</summary>
    private sealed class SlowHandler : HttpMessageHandler
    {
        public int CallCount;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref CallCount);
            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(call == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StreamContent(new SlowStream("{\"success\":true,\"eventId\":\"evt_1\"}"u8.ToArray()))
            };
        }
    }

    private sealed class SlowStream(byte[] content) : MemoryStream(content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            return Read(buffer.Span);
        }
    }

    // Budget 1.7s: attempt one times out at 0.5s, the 1s wait fits, attempt two gets the 0.2s left.
    [Fact]
    public async Task TotalTime_IsBoundedByTimeoutPlusMaxRetryDelay()
    {
        var handler = DelegateHandler.Hang();
        var client = CreateClient(handler, o =>
        {
            o.ThrowOnError = true;
            o.Timeout = TimeSpan.FromMilliseconds(500);
            o.MaxRetryDelay = TimeSpan.FromMilliseconds(1200);
        });

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(2, handler.CallCount);
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(1700 + 500), $"took {watch.Elapsed.TotalSeconds:0.##}s");
    }

    // With no room left in the budget the retry is skipped rather than started and cut short.
    [Fact]
    public async Task RetryIsSkippedWhenItsWaitDoesNotFit()
    {
        var handler = DelegateHandler.Hang();
        var client = CreateClient(handler, o =>
        {
            o.ThrowOnError = true;
            o.Timeout = TimeSpan.FromMilliseconds(300);
            o.MaxRetryDelay = TimeSpan.Zero;
        });

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(1, handler.CallCount);
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(900), $"took {watch.Elapsed.TotalSeconds:0.##}s");
    }

    #endregion

    #region HttpClient and BaseUrl

    // Two clients on one HttpClient used to append a second key to DefaultRequestHeaders, which
    // went out as "ld_x, ld_x" and was refused.
    [Fact]
    public async Task SharedHttpClient_IsNotModified()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var http = new HttpClient(handler);
        var timeout = http.Timeout;
        var first = new LogDuckClient(http, Options.Create(new LogDuckOptions { ApiKey = "ld_a", Source = "s" }));
        var second = new LogDuckClient(http, Options.Create(new LogDuckOptions { ApiKey = "ld_b", Source = "s" }));

        await first.SendEventAsync(Event());
        await second.SendEventAsync(Event());

        Assert.Empty(http.DefaultRequestHeaders);
        Assert.Null(http.BaseAddress);
        Assert.Equal(timeout, http.Timeout);
        Assert.Equal(new[] { "ld_a" }, handler.Requests[0].Headers.GetValues("X-API-Key"));
        Assert.Equal(new[] { "ld_b" }, handler.Requests[1].Headers.GetValues("X-API-Key"));
    }

    [Theory]
    [InlineData(null, "https://api.logduck.com/v1/events")]
    [InlineData("http://localhost:5001", "http://localhost:5001/v1/events")]
    [InlineData("https://api.test.logduck.com/", "https://api.test.logduck.com/v1/events")]
    [InlineData("https://example.com/logduck", "https://example.com/logduck/v1/events")]
    public async Task BaseUrl_DecidesTheRequestUrl(string? baseUrl, string expected)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o =>
        {
            if (baseUrl != null) o.BaseUrl = baseUrl;
        });

        await client.SendEventAsync(Event());

        Assert.Equal(expected, handler.Requests[0].RequestUri!.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://example.com")]
    public async Task InvalidBaseUrl_FailsWithoutSending(string baseUrl)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o => o.BaseUrl = baseUrl);

        Assert.False(client.ValidateConfiguration());
        Assert.Null(await client.SendEventAsync(Event()));
        Assert.Equal(0, handler.CallCount);
    }

    #endregion
}

/// <summary>
/// A handler driven by a delegate, recording each request and its body.
/// </summary>
public class DelegateHandler : HttpMessageHandler
{
    private readonly Func<CancellationToken, Task<HttpResponseMessage>> _respond;
    private int _callCount;

    public int CallCount => _callCount;
    public List<HttpRequestMessage> Requests { get; } = new();
    public List<string> Bodies { get; } = new();

    private DelegateHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) => _respond = respond;

    public static DelegateHandler Respond(HttpStatusCode status, string body, string? retryAfter = null) =>
        new(_ =>
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            if (retryAfter != null)
                response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
            return Task.FromResult(response);
        });

    /// <summary>Never answers; returns only when the request is cancelled.</summary>
    public static DelegateHandler Hang() =>
        new(async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _callCount);
        lock (Requests) Requests.Add(request);
        if (request.Content != null)
            Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        return await _respond(cancellationToken);
    }
}
