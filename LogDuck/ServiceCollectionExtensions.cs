using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LogDuck;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddLogDuck(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LogDuckOptions>(configuration.GetSection("LogDuck"));
        services.AddHttpClient<ILogDuckClient, LogDuckClient>();
        return services;
    }

    public static IServiceCollection AddLogDuck(this IServiceCollection services, Action<LogDuckOptions> configure)
    {
        services.Configure(configure);
        services.AddHttpClient<ILogDuckClient, LogDuckClient>();
        return services;
    }
}
