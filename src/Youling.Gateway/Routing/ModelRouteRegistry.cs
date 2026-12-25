using Microsoft.Extensions.Options;
using Youling.Gateway.Protocol;
using Youling.Gateway.Providers;

namespace Youling.Gateway.Routing;

/// <summary>
/// 客户端只能请求服务端预配置的路由名，不能指定供应商、模型 ID、SDK 参数或密钥。
/// </summary>
public sealed class ModelRouteRegistry
{
    private readonly GatewayRuntimeOptions _options;
    private readonly IReadOnlyDictionary<string, ResolvedProviderRoute> _routes;

    public ModelRouteRegistry(
        IEnumerable<IModelProviderAdapter> adapters,
        IOptions<GatewayRuntimeOptions> options)
    {
        _options = options.Value;
        var adaptersById = adapters.ToDictionary(
            adapter => adapter.Descriptor.AdapterId,
            StringComparer.Ordinal);
        var routes = new Dictionary<string, ResolvedProviderRoute>(StringComparer.Ordinal);
        foreach (var route in _options.Routes.Where(route => route.Enabled))
        {
            if (!route.IsValid
                || !adaptersById.TryGetValue(route.AdapterId, out var adapter)
                || route.Tasks.Any(task => !adapter.Descriptor.SupportedTasks.Contains(task))
                || !routes.TryAdd(route.Route, new(route, adapter)))
            {
                throw new InvalidOperationException(
                    $"Model route '{route.Route}' is invalid or its adapter is unavailable.");
            }
        }

        _routes = routes;
    }

    public int RouteCount => _routes.Count;

    public ResolvedProviderRoute? Resolve(
        string route,
        GatewayTaskKind task,
        string outputContract)
    {
        if (!_routes.TryGetValue(route, out var resolved)
            || !resolved.Configuration.Tasks.Contains(task)
            || resolved.Configuration.OutputContract != outputContract)
        {
            return null;
        }

        return resolved;
    }

    public GatewayManifest GetManifest()
    {
        var routes = _routes.Values
            .Select(resolved => resolved.Configuration)
            .OrderBy(route => route.Route, StringComparer.Ordinal)
            .Select(route => new ModelRouteManifest(
                route.Route,
                route.AdapterId,
                route.ModelId,
                route.ModelVersion,
                route.PromptId,
                route.PromptVersion,
                route.OutputContract,
                route.Tasks.ToArray()))
            .ToArray();
        return new GatewayManifest(
            GatewayProtocol.CurrentVersion,
            _options.ManifestVersion,
            routes);
    }
}
