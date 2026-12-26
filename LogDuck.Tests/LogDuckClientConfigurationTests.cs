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
    [InlineData("ld_ab\u00E6cd")]
    [InlineData("ld_ab\u2026cd")]
    public async Task ApiKey_WithACharacterAHeaderCannotCarry_FailsLocallyWithoutLeakingIt(string key)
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
        Assert.DoesNotContain("ld_", ex.Message);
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

    // Following a redirect would hand X-API-Key to wherever it points.
    [Fact]
    public async Task AddLogDuck_DoesNotFollowRedirects()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requests = 0;
        var server = Task.Run(async () =>
        {
            while (true)
            {
                using var connection = await listener.AcceptTcpClientAsync();
                var stream = connection.GetStream();
                _ = await stream.ReadAsync(new byte[65536]);
                requests++;
                await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 307 Temporary Redirect\r\nLocation: http://127.0.0.1:{port}/elsewhere\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
            }
        });
        var services = new ServiceCollection();
        services.AddLogDuck(o =>
        {
            o.ApiKey = "ld_test_key";
            o.Source = "test-service";
            o.BaseUrl = $"http://127.0.0.1:{port}";
            o.ThrowOnError = true;
        });
        using var provider = services.BuildServiceProvider();

        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => provider.GetRequiredService<ILogDuckClient>().SendEventAsync(Event()));

        Assert.Equal(HttpStatusCode.TemporaryRedirect, ex.StatusCode);
        Assert.Equal(1, requests);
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

    // "Timeout": 30 in appsettings.json is 30 days, which used to switch the limit off.
    [Theory]
    [InlineData("30")]
    [InlineData("0")]
    [InlineData("-00:00:05")]
    public async Task ImplausibleTimeout_IsReportedAndTheDefaultUsed(string configured)
    {
        var logger = new CapturingLogger();
        var client = CreateClient(DelegateHandler.Respond(HttpStatusCode.OK, Success),
            o => o.Timeout = TimeSpan.Parse(configured), logger);

        Assert.Contains(logger.Messages, m => m.Contains("Timeout is") && m.Contains("00:00:30"));
        Assert.False(client.ValidateConfiguration());
        Assert.NotNull(await client.SendEventAsync(Event()));
    }

    [Fact]
    public async Task HugeMaxRetryDelay_DoesNotThrow()
    {
        var client = CreateClient(DelegateHandler.Respond(HttpStatusCode.OK, Success), o => o.MaxRetryDelay = TimeSpan.MaxValue);

        Assert.NotNull(await client.SendEventAsync(Event()));
    }

    // Aspire's defaults add this handler to every HttpClient.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddLogDuck_IsNotRetriedByTheAppsResilienceHandler(bool defaultsFirst)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.TooManyRequests,
            "{\"error\":{\"code\":\"EVENT_CAP_EXCEEDED\",\"message\":\"cap\"}}", retryAfter: "3600");
        var services = new ServiceCollection();
        void AddDefaults() => services.ConfigureHttpClientDefaults(http =>
        {
            http.ConfigurePrimaryHttpMessageHandler(() => handler);
            http.AddStandardResilienceHandler();
        });
        if (defaultsFirst) AddDefaults();
        services.AddLogDuck(o =>
        {
            o.ApiKey = "ld_test_key";
            o.Source = "test-service";
            o.ThrowOnError = true;
        });
        if (!defaultsFirst) AddDefaults();
        using var provider = services.BuildServiceProvider();

        var ex = await Assert.ThrowsAsync<LogDuckException>(
            () => provider.GetRequiredService<ILogDuckClient>().SendEventAsync(Event()));

        Assert.Equal("EVENT_CAP_EXCEEDED", ex.Code);
        Assert.Equal(1, handler.CallCount);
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

        Assert.Null(ex.StatusCode);
        Assert.IsType<IOException>(ex.InnerException);
    }

    #endregion

    #region Numbers in data

    // The server re-serialises data with JSON.stringify before measuring it, and 1E+20 is
    // 100000000000000000000 there. Data the client measured at 57,327 bytes was 124,111 bytes to
    // the server, and refused.
    [Fact]
    public async Task LargeDoubles_AreMeasuredAsTheServerMeasuresThem()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler, o => o.ThrowOnError = true);
        var data = new Dictionary<string, object?>();
        for (var i = 0; i < 4174; i++)
            data[$"k{i}"] = 1e20;

        var ex = await Assert.ThrowsAsync<LogDuckException>(() =>
            client.SendEventAsync(new LogDuckEvent { Type = "test.event", Data = data }));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("57344", ex.Message);
        Assert.Equal(0, handler.CallCount);
    }

    // Each expected text is what JSON.stringify writes for the same value.
    [Theory]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(1e21, "1e+21")]
    [InlineData(1.5e19, "15000000000000000000")]
    [InlineData(1e15, "1000000000000000")]
    [InlineData(0.00001, "0.00001")]
    [InlineData(0.000001, "0.000001")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(-2.5e-8, "-2.5e-8")]
    [InlineData(0.1, "0.1")]
    [InlineData(123.456, "123.456")]
    [InlineData(-42.0, "-42")]
    [InlineData(100.0, "100")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(1.7976931348623157e308, "1.7976931348623157e+308")]
    [InlineData(123456789012345680000.0, "123456789012345680000")]
    public async Task Doubles_AreWrittenAsJavaScriptWritesThem(double value, string expected)
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent
        {
            Type = "test.event",
            Data = new Dictionary<string, object?> { ["v"] = value, ["nested"] = new { f = value } }
        });

        using var body = JsonDocument.Parse(handler.Bodies[0]);
        var data = body.RootElement.GetProperty("data");
        Assert.Equal(expected, data.GetProperty("v").GetRawText());
        Assert.Equal(expected, data.GetProperty("nested").GetProperty("f").GetRawText());
        Assert.Equal(value, data.GetProperty("v").GetDouble());
    }

    [Fact]
    public async Task Floats_AreWrittenAsTheDoubleTheServerReads()
    {
        var handler = DelegateHandler.Respond(HttpStatusCode.OK, Success);
        var client = CreateClient(handler);

        await client.SendEventAsync(new LogDuckEvent
        {
            Type = "test.event",
            Data = new Dictionary<string, object?> { ["a"] = 0.1f, ["b"] = 1e20f, ["c"] = 7 }
        });

        Assert.Contains("\"a\":0.1,\"b\":100000000000000000000,\"c\":7", handler.Bodies[0]);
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
