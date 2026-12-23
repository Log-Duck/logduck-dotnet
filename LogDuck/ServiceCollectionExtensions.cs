using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LogDuck;

/// <summary>
/// Extension methods for registering LogDuck services with dependency injection.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds LogDuck services using configuration from the "LogDuck" section.
    /// </summary>
    public static IServiceCollection AddLogDuck(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LogDuckOptions>(configuration.GetSection("LogDuck"));
        AddClient(services);
        return services;
    }

    /// <summary>
    /// Adds LogDuck services using a configuration action.
    /// </summary>
    public static IServiceCollection AddLogDuck(this IServiceCollection services, Action<LogDuckOptions> configure)
    {
        services.Configure(configure);
        AddClient(services);
        return services;
    }

    // The typed client is the SDK's own, so its HttpClient.Timeout (100 seconds by default) is
    // switched off: LogDuckOptions.Timeout and the send's total budget are the limits that apply.
    // Redirects are off too: the API never sends one, and following it would hand X-API-Key to
    // wherever it points.
    private static void AddClient(IServiceCollection services) =>
        services
            .AddHttpClient<ILogDuckClient, LogDuckClient>(http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler((handler, _) =>
            {
                if (handler is SocketsHttpHandler sockets) sockets.AllowAutoRedirect = false;
                else if (handler is HttpClientHandler client) client.AllowAutoRedirect = false;
            });
}
