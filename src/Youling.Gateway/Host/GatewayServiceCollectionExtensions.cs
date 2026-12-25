using Youling.Gateway.Limits;
using Youling.Gateway.Providers;
using Youling.Gateway.Routing;
using Youling.Gateway.Security;

namespace Youling.Gateway.Host;

public static class GatewayServiceCollectionExtensions
{
    public static IServiceCollection AddYoulingGateway(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<GatewaySecurityOptions>(
            configuration.GetSection(GatewaySecurityOptions.SectionName));
        services.Configure<GatewayRuntimeOptions>(
            configuration.GetSection(GatewayRuntimeOptions.SectionName));
        services.AddSingleton<IGatewayClock, SystemGatewayClock>();
        services.AddSingleton<DeviceTokenService>();
        services.AddSingleton<GatewayUsageLimiter>();
        services.AddSingleton<ProviderCircuitBreaker>();
        services.AddSingleton<ModelRouteRegistry>();
        services.AddSingleton<ProviderExecutionService>();
        return services;
    }
}
