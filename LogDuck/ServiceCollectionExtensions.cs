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
        services.AddHttpClient<ILogDuckClient, LogDuckClient>();
        return services;
    }

    /// <summary>
    /// Adds LogDuck services using a configuration action.
    /// </summary>
    public static IServiceCollection AddLogDuck(this IServiceCollection services, Action<LogDuckOptions> configure)
    {
        services.Configure(configure);
        services.AddHttpClient<ILogDuckClient, LogDuckClient>();
        return services;
    }
}
