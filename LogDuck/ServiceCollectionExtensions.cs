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
    // A resilience handler the app adds to every HttpClient (Aspire's defaults do) is taken off: it
    // would retry on top of the SDK's own retry, wait on a reached monthly cap and hide the server's
    // answer. Matched by name, because a reference to its package would be one for every user.
    // Redirects are off too: the API never sends one, and following it would hand X-API-Key to
    // wherever it points.
    private static void AddClient(IServiceCollection services) =>
        services
            .AddHttpClient<ILogDuckClient, LogDuckClient>(http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler((handler, _) =>
            {
                if (handler is SocketsHttpHandler sockets) sockets.AllowAutoRedirect = false;
                else if (handler is HttpClientHandler client) client.AllowAutoRedirect = false;
            })
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) =>
            {
                foreach (var handler in handlers.Where(h => h.GetType().Name == "ResilienceHandler").ToList())
                    handlers.Remove(handler);
            });
}
