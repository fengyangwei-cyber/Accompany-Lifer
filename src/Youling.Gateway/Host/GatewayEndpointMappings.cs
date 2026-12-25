using System.Text.Json;
using Microsoft.Extensions.Options;
using Youling.Gateway.Limits;
using Youling.Gateway.Protocol;
using Youling.Gateway.Providers;
using Youling.Gateway.Routing;
using Youling.Gateway.Security;
using Youling.Gateway.Validation;

namespace Youling.Gateway.Host;

public static class GatewayEndpointMappings
{
    public static WebApplication MapYoulingGateway(this WebApplication app)
    {
        app.MapGet(
            "/health",
            (
                IOptions<GatewaySecurityOptions> security,
                IOptions<GatewayRuntimeOptions> runtime,
                ModelRouteRegistry routes) =>
                Results.Json(
                    new GatewayHealthResponse(
                        "youling-gateway",
                        security.Value.IsConfigured && runtime.Value.IsValid
                            ? routes.RouteCount > 0 ? "ready" : "route-not-configured"
                            : "configuration-incomplete",
                        GatewayProtocol.CurrentVersion,
                        security.Value.IsConfigured,
                        routes.RouteCount),
                    GatewayJson.Options));

        app.MapPost("/v1/auth/device-token", AuthenticateDeviceAsync);
        app.MapGet("/v1/manifest", GetManifestAsync);
        app.MapPost("/v1/tasks/stream", StreamTaskAsync);
        return app;
    }

    private static async Task AuthenticateDeviceAsync(
        HttpContext context,
        DeviceTokenService tokenService)
    {
        var body = await ReadBoundedBodyAsync(
                context.Request.Body,
                16 * 1024,
                context.RequestAborted)
            .ConfigureAwait(false);
        if (body is null)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await WriteProblemAsync(
                context.Response,
                "request_too_large",
                "Authentication request is too large.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        DeviceTokenRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<DeviceTokenRequest>(
                body,
                GatewayJson.Options);
        }
        catch (JsonException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await WriteProblemAsync(
                context.Response,
                "invalid_json",
                "Authentication request is malformed.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }
        finally
        {
            Array.Clear(body);
        }

        if (request is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await WriteProblemAsync(
                context.Response,
                "invalid_request",
                "Authentication request is required.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        var result = tokenService.Issue(request);
        if (result.Failure != GatewayTokenFailure.None || result.Token is null)
        {
            context.Response.StatusCode = result.Failure switch
            {
                GatewayTokenFailure.NotConfigured => StatusCodes.Status503ServiceUnavailable,
                GatewayTokenFailure.InvalidRequest => StatusCodes.Status400BadRequest,
                GatewayTokenFailure.ReplayDetected => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status401Unauthorized
            };
            await WriteProblemAsync(
                context.Response,
                "device_authentication_failed",
                "Device authentication was not accepted.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.Headers.CacheControl = "no-store";
        await JsonSerializer.SerializeAsync(
                context.Response.Body,
                result.Token,
                GatewayJson.Options,
                context.RequestAborted)
            .ConfigureAwait(false);
    }

    private static async Task GetManifestAsync(
        HttpContext context,
        DeviceTokenService tokens,
        ModelRouteRegistry routes)
    {
        var authentication = AuthenticateRequest(
            context,
            tokens,
            GatewayScopes.ManifestRead);
        if (authentication.Failure != GatewayTokenFailure.None)
        {
            await WriteAuthenticationFailureAsync(
                context.Response,
                authentication.Failure,
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.Headers.CacheControl = "no-store";
        await JsonSerializer.SerializeAsync(
                context.Response.Body,
                routes.GetManifest(),
                GatewayJson.Options,
                context.RequestAborted)
            .ConfigureAwait(false);
    }

    private static async Task StreamTaskAsync(
        HttpContext context,
        DeviceTokenService tokens,
        GatewayUsageLimiter usageLimiter,
        ModelRouteRegistry routes,
        ProviderExecutionService executor)
    {
        var authentication = AuthenticateRequest(
            context,
            tokens,
            GatewayScopes.TaskExecute);
        if (authentication.Failure != GatewayTokenFailure.None
            || authentication.Device is null)
        {
            await WriteAuthenticationFailureAsync(
                context.Response,
                authentication.Failure,
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        var requestBytes = await ReadBoundedBodyAsync(
                context.Request.Body,
                GatewayProtocol.MaximumRequestBytes,
                context.RequestAborted)
            .ConfigureAwait(false);
        if (requestBytes is null)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await WriteProblemAsync(
                context.Response,
                "request_too_large",
                "Task request exceeds the gateway byte limit.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        GatewayTaskRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<GatewayTaskRequest>(
                requestBytes,
                GatewayJson.Options);
        }
        catch (JsonException)
        {
            request = null;
        }
        finally
        {
            Array.Clear(requestBytes);
        }

        if (request is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await WriteProblemAsync(
                context.Response,
                "invalid_json",
                "Task request is malformed or contains unknown fields.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        var validationProblem = GatewayRequestValidator.Validate(request);
        if (validationProblem is not null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await JsonSerializer.SerializeAsync(
                    context.Response.Body,
                    validationProblem,
                    GatewayJson.Options,
                    context.RequestAborted)
                .ConfigureAwait(false);
            return;
        }

        var route = routes.Resolve(
            request.Route,
            request.Task,
            request.OutputContract);
        if (route is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await WriteProblemAsync(
                context.Response,
                "route_unavailable",
                "Requested route, task, or output contract is unavailable.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (!usageLimiter.TryAcquire(
                authentication.Device.DeviceId,
                request.MaxOutputCharacters,
                out var usageLease)
            || usageLease is null)
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "60";
            await WriteProblemAsync(
                context.Response,
                "quota_exceeded",
                "Device request quota is exhausted.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        using (usageLease)
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/x-ndjson";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            var invocation = new ProviderInvocation(
                request.RequestId,
                request.Route,
                request.Task,
                request.OutputContract,
                request.MaxOutputCharacters,
                request.Input, request.CompanionName);

            try
            {
                await foreach (var providerEvent in executor.ExecuteAsync(
                                   route,
                                   invocation,
                                   context.RequestAborted)
                                   .ConfigureAwait(false))
                {
                    var streamEvent = MapProviderEvent(
                        request.RequestId,
                        providerEvent);
                    await JsonSerializer.SerializeAsync(
                            context.Response.Body,
                            streamEvent,
                            GatewayJson.Options,
                            context.RequestAborted)
                        .ConfigureAwait(false);
                    await context.Response.Body
                        .WriteAsync("\n"u8.ToArray(), context.RequestAborted)
                        .ConfigureAwait(false);
                    await context.Response.Body.FlushAsync(context.RequestAborted)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // 客户端取消后不继续生成、不记录请求内容。
            }
        }
    }

    private static GatewayStreamEvent MapProviderEvent(
        Guid requestId,
        ProviderExecutionEvent providerEvent)
    {
        var type = providerEvent.Type switch
        {
            ProviderExecutionEventType.TextDelta => GatewayStreamEventType.TextDelta,
            ProviderExecutionEventType.Completed => GatewayStreamEventType.Completed,
            _ => GatewayStreamEventType.Error
        };
        GatewayStructuredOutput? structured = null;
        if (providerEvent.ValidatedStructuredJson is not null)
        {
            structured = JsonSerializer.Deserialize<GatewayStructuredOutput>(
                providerEvent.ValidatedStructuredJson,
                GatewayJson.Options);
        }

        return new GatewayStreamEvent(
            GatewayProtocol.CurrentVersion,
            requestId,
            providerEvent.Sequence,
            type,
            providerEvent.TextDelta,
            structured,
            providerEvent.Error);
    }

    private static GatewayTokenValidation AuthenticateRequest(
        HttpContext context,
        DeviceTokenService tokens,
        string requiredScope)
    {
        var authorization = context.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.Ordinal))
        {
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        return tokens.Validate(authorization[prefix.Length..], requiredScope);
    }

    private static async Task WriteAuthenticationFailureAsync(
        HttpResponse response,
        GatewayTokenFailure failure,
        CancellationToken cancellationToken)
    {
        response.StatusCode = failure switch
        {
            GatewayTokenFailure.NotConfigured => StatusCodes.Status503ServiceUnavailable,
            GatewayTokenFailure.ScopeDenied => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status401Unauthorized
        };
        await WriteProblemAsync(
            response,
            "device_authentication_failed",
            "Device access token is not accepted.",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteProblemAsync(
        HttpResponse response,
        string code,
        string message,
        CancellationToken cancellationToken)
    {
        response.ContentType = "application/json";
        response.Headers.CacheControl = "no-store";
        await JsonSerializer.SerializeAsync(
                response.Body,
                new GatewayProblem(code, message),
                GatewayJson.Options,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<byte[]?> ReadBoundedBodyAsync(
        Stream body,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[maximumBytes + 1];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await body.ReadAsync(
                    buffer.AsMemory(total),
                    cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                var result = buffer.AsSpan(0, total).ToArray();
                Array.Clear(buffer);
                return result;
            }

            total += read;
        }

        Array.Clear(buffer);
        return null;
    }
}
