using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace LogDuck.Tests;

/// <summary>
/// The API key, BaseUrl and HttpClient.Timeout as configured, which responses and exceptions are
/// retried, and how numbers in data are measured.
/// </summary>
public class LogDuckClientConfigurationTests
{
    private const string Success = "{\"success\":true,\"eventId\":\"evt_1\",\"time\":\"2026-12-21T10:00:00Z\"}";

    private static LogDuckClient CreateClient(
        HttpMessageHandler handler, Action<LogDuckOptions>? configure = null, ILogger<LogDuckClient>? logger = null)
    {
        var options = new LogDuckOptions { ApiKey = "ld_test_key", Source = "test-service" };
        configure?.Invoke(options);
        return new LogDuckClient(new HttpClient(handler), Options.Create(options), logger);
    }

    private static LogDuckEvent Event() => new() { Type = "test.event" };

    #region API key

    // A key read from a secret file ends in a newline. Sent as it was, the bare LF ended the
    // headers early, so the idempotency key and the body were lost.
    [Theory]
    [InlineData("ld_abc\n")]
    [InlineData("ld_abc\r\n")]
    [InlineData("  ld_abc\t")]
    public async Task ApiKey_SurroundingWhitespace_IsTrimmed(string key)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o => o.ApiKey = key);

        Assert.True(client.ValidateConfiguration());
        Assert.NotNull(await client.SendEventAsync(Event()));
        Assert.Equal(new[] { "ld_abc" }, handler.Requests[0].Headers.GetValues("X-API-Key"));
    }

    [Theory]
    [InlineData("ld_ab\ncd")]
    [InlineData("ld_ab\rcd")]
    [InlineData("ld_ab\tcd")]
    [InlineData("ld_ab\u0001cd")]
    [InlineData("ld_ab\u007Fcd")]
    public async Task ApiKey_WithAControlCharacter_FailsLocallyWithoutLeakingIt(string key)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var logger = new CapturingLogger();
        var client = CreateClient(handler, o =>
        {
            o.ApiKey = key;
            o.ThrowOnError = true;
        }, logger);

        Assert.False(client.ValidateConfiguration());
        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("API key is invalid", ex.Message);
        Assert.Null(ex.Code);
        Assert.Equal(0, handler.CallCount);
        Assert.DoesNotContain("ab", ex.Message);
        Assert.All(logger.Messages, m => Assert.DoesNotContain("ld_ab", m));
        Assert.NotEmpty(logger.Messages);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n")]
    public async Task ApiKey_EmptyOrBlank_FailsLocally(string key)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o =>
        {
            o.ApiKey = key;
            o.ThrowOnError = true;
        });

        Assert.False(client.ValidateConfiguration());
        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("API key is not configured", ex.Message);
        Assert.Equal(0, handler.CallCount);
    }

    #endregion

    #region BaseUrl

    [Theory]
    [InlineData("http://localhost:5001", "http://localhost:5001/v1/events")]
    [InlineData("http://127.0.0.1:5001", "http://127.0.0.1:5001/v1/events")]
    [InlineData("http://[::1]:5001", "http://[::1]:5001/v1/events")]
    [InlineData("https://api.logduck.com", "https://api.logduck.com/v1/events")]
    public async Task BaseUrl_HttpsOrLoopbackHttp_IsUsed(string baseUrl, string expected)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o => o.BaseUrl = baseUrl);

        Assert.True(client.ValidateConfiguration());
        await client.SendEventAsync(Event());

        Assert.Equal(expected, handler.Requests[0].RequestUri!.ToString());
    }

    // Plain http to anywhere else puts the API key on the wire unencrypted.
    [Theory]
    [InlineData("http://api.logduck.com")]
    [InlineData("http://192.168.1.10:5001")]
    [InlineData("http://localhost.example.com")]
    [InlineData("https://")]
    [InlineData("/relative/path")]
    public async Task BaseUrl_PlainHttpToARemoteHostOrNoHost_IsInvalid(string baseUrl)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o =>
        {
            o.BaseUrl = baseUrl;
            o.ThrowOnError = true;
        });

        Assert.False(client.ValidateConfiguration());
        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("BaseUrl", ex.Message);
        Assert.Equal(0, handler.CallCount);
    }

    #endregion

    #region HttpClient.Timeout

    // The factory's default HttpClient.Timeout is 100 seconds, which silently capped a longer or
    // infinite LogDuckOptions.Timeout.
    [Fact]
    public void AddLogDuck_RegistersAnHttpClientWithoutItsOwnTimeout()
    {
        var services = new ServiceCollection();
        services.AddLogDuck(o =>
        {
            o.ApiKey = "ld_test_key";
            o.Source = "test-service";
        });
        using var provider = services.BuildServiceProvider();

        var factory = provider.GetRequiredService<IHttpClientFactory>();

        Assert.Equal(Timeout.InfiniteTimeSpan, factory.CreateClient(nameof(ILogDuckClient)).Timeout);
        Assert.IsType<LogDuckClient>(provider.GetRequiredService<ILogDuckClient>());
    }

    [Fact]
    public void ShorterHttpClientTimeout_IsReportedNotSilent()
    {
        var logger = new CapturingLogger();
        var http = new HttpClient(DelegateHandler.Respond(HttpStatusCode.OK, Success)) { Timeout = TimeSpan.FromSeconds(1) };

        var client = new LogDuckClient(http, Options.Create(new LogDuckOptions
        {
            ApiKey = "ld_test_key",
            Source = "test-service",
            Timeout = Timeout.InfiniteTimeSpan
        }), logger);

        Assert.Contains(logger.Messages, m => m.Contains("HttpClient.Timeout"));
        Assert.True(client.ValidateConfiguration());
    }

    [Fact]
    public void LongerHttpClientTimeout_IsNotReported()
    {
        var logger = new CapturingLogger();
        var http = new HttpClient(DelegateHandler.Respond(HttpStatusCode.OK, Success)); // 100 s

        _ = new LogDuckClient(http, Options.Create(new LogDuckOptions { ApiKey = "ld_test_key", Source = "test-service" }), logger);

        Assert.DoesNotContain(logger.Messages, m => m.Contains("HttpClient.Timeout"));
    }

    #endregion

    #region What is retried

    // A 3xx that reaches the client is not transient; it used to be retried like a 5xx.
    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.NotModified)]
    public async Task Redirect_IsNotRetried(HttpStatusCode status)
    {
        var handler = DelegateHandler.Respond(status, "");
        var client = CreateClient(handler, o => o.ThrowOnError = true);

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(status, ex.StatusCode);
        Assert.Equal(1, handler.CallCount);
    }

    // A DelegatingHandler or a streamed read can throw these for a reset connection. They were
    // reported as a server 500 and not retried.
    public static TheoryData<Exception> NetworkExceptions() => new()
    {
        new IOException("connection reset"),
        new HttpIOException(HttpRequestError.ResponseEnded, "response ended"),
        new SocketException((int)SocketError.ConnectionReset)
    };

    [Theory]
    [MemberData(nameof(NetworkExceptions))]
    public async Task NetworkException_IsRetried(Exception exception)
    {
        var handler = new ExceptionThenSuccessHandler(exception, Success);
        var client = CreateClient(handler);

        Assert.NotNull(await client.SendEventAsync(Event()));
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task NetworkException_IsReportedAsANetworkFailure()
    {
        var handler = new ExceptionThenSuccessHandler(new IOException("connection reset"), Success);
        var client = CreateClient(handler, o =>
        {
            o.ThrowOnError = true;
            o.RetryEnabled = false;
        });

        var ex = await Assert.ThrowsAsync<LogDuckException>(() => client.SendEventAsync(Event()));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.IsType<IOException>(ex.InnerException);
    }

    #endregion
}

internal sealed class CapturingLogger : ILogger<LogDuckClient>
{
    public List<string> Messages { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        lock (Messages)
            Messages.Add(formatter(state, exception) + (exception is null ? "" : " | " + exception));
    }
}
