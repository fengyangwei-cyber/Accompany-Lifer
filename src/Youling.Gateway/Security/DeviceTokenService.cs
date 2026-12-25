using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Youling.Gateway.Protocol;

namespace Youling.Gateway.Security;

/// <summary>
/// 设备认证与短期访问凭证。设备共享密钥和签名密钥只存在网关配置中，
/// 客户端令牌不包含供应商信息，也不能修改网关路由。
/// </summary>
public sealed class DeviceTokenService(
    IOptions<GatewaySecurityOptions> options,
    IGatewayClock clock)
{
    private static readonly JsonSerializerOptions TokenJsonOptions = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 8,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    private readonly GatewaySecurityOptions _options = options.Value;
    private readonly IGatewayClock _clock = clock;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _usedNonces = new();

    public DeviceTokenIssueResult Issue(DeviceTokenRequest request)
    {
        if (!_options.IsConfigured)
        {
            return new(GatewayTokenFailure.NotConfigured, null);
        }

        if (request.ProtocolVersion != GatewayProtocol.CurrentVersion
            || string.IsNullOrWhiteSpace(request.DeviceId)
            || request.DeviceId.Length > 64
            || string.IsNullOrWhiteSpace(request.Nonce)
            || request.Nonce.Length is < 16 or > 128
            || string.IsNullOrWhiteSpace(request.Proof)
            || request.Proof.Length is < 1 or > 256
            || !_options.Devices.TryGetValue(request.DeviceId, out var device))
        {
            return new(GatewayTokenFailure.InvalidRequest, null);
        }

        var now = _clock.UtcNow;
        DateTimeOffset requestTime;
        try
        {
            requestTime = DateTimeOffset.FromUnixTimeSeconds(request.UnixTimeSeconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return new(GatewayTokenFailure.InvalidRequest, null);
        }

        if ((now - requestTime).Duration()
            > TimeSpan.FromSeconds(_options.RequestClockSkewSeconds))
        {
            return new(GatewayTokenFailure.Expired, null);
        }

        byte[] suppliedProof;
        try
        {
            suppliedProof = Convert.FromBase64String(request.Proof);
        }
        catch (FormatException)
        {
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        var proofPayload = Encoding.UTF8.GetBytes(
            $"{request.ProtocolVersion}\n{request.DeviceId}\n{request.UnixTimeSeconds}\n{request.Nonce}");
        var expectedProof = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(device.Secret),
            proofPayload);
        if (!CryptographicOperations.FixedTimeEquals(suppliedProof, expectedProof))
        {
            CryptographicOperations.ZeroMemory(expectedProof);
            CryptographicOperations.ZeroMemory(suppliedProof);
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        CryptographicOperations.ZeroMemory(expectedProof);
        CryptographicOperations.ZeroMemory(suppliedProof);
        var nonceKey = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{request.DeviceId}\n{request.Nonce}")));
        var replayExpiry = now.AddSeconds(_options.RequestClockSkewSeconds * 2);
        if (!_usedNonces.TryAdd(nonceKey, replayExpiry))
        {
            return new(GatewayTokenFailure.ReplayDetected, null);
        }

        RemoveExpiredNonces(now);
        var expiresAt = now.AddSeconds(_options.TokenLifetimeSeconds);
        var tokenId = Guid.NewGuid().ToString("N");
        var token = CreateToken(
            new TokenPayload(
                GatewayProtocol.CurrentVersion,
                request.DeviceId,
                tokenId,
                now,
                expiresAt,
                device.Scopes.ToArray()),
            _options.TokenSigningKey);
        return new(
            GatewayTokenFailure.None,
            new DeviceTokenResponse(
                GatewayProtocol.CurrentVersion,
                token,
                expiresAt,
                device.Scopes.ToArray()));
    }

    public GatewayTokenValidation Validate(
        string accessToken,
        string requiredScope)
    {
        if (!_options.IsConfigured)
        {
            return new(GatewayTokenFailure.NotConfigured, null);
        }

        if (string.IsNullOrWhiteSpace(accessToken)
            || string.IsNullOrWhiteSpace(requiredScope))
        {
            return new(GatewayTokenFailure.InvalidRequest, null);
        }

        var parts = accessToken.Split('.');
        if (parts.Length != 2
            || parts.Any(string.IsNullOrWhiteSpace)
            || parts.Any(part => part.Length > 4096))
        {
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        byte[] payloadBytes;
        byte[] suppliedSignature;
        try
        {
            payloadBytes = Base64Url.DecodeFromChars(parts[0]);
            suppliedSignature = Base64Url.DecodeFromChars(parts[1]);
        }
        catch (FormatException)
        {
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        var expectedSignature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(_options.TokenSigningKey),
            payloadBytes);
        if (!CryptographicOperations.FixedTimeEquals(suppliedSignature, expectedSignature))
        {
            CryptographicOperations.ZeroMemory(payloadBytes);
            CryptographicOperations.ZeroMemory(suppliedSignature);
            CryptographicOperations.ZeroMemory(expectedSignature);
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        CryptographicOperations.ZeroMemory(suppliedSignature);
        CryptographicOperations.ZeroMemory(expectedSignature);
        TokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<TokenPayload>(
                payloadBytes,
                TokenJsonOptions);
        }
        catch (JsonException)
        {
            payload = null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payloadBytes);
        }

        if (payload is null
            || payload.ProtocolVersion != GatewayProtocol.CurrentVersion
            || string.IsNullOrWhiteSpace(payload.DeviceId)
            || string.IsNullOrWhiteSpace(payload.TokenId)
            || payload.Scopes is null
            || payload.Scopes.Any(scope =>
                scope is not GatewayScopes.TaskExecute and not GatewayScopes.ManifestRead)
            || !_options.Devices.TryGetValue(payload.DeviceId, out var configuredDevice)
            || payload.ExpiresAt <= payload.IssuedAt)
        {
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        if (payload.ExpiresAt <= _clock.UtcNow)
        {
            return new(GatewayTokenFailure.Expired, null);
        }

        var configuredScopes = configuredDevice.Scopes.ToHashSet(StringComparer.Ordinal);
        var tokenScopes = payload.Scopes.ToHashSet(StringComparer.Ordinal);
        if (!tokenScopes.IsSubsetOf(configuredScopes))
        {
            return new(GatewayTokenFailure.AuthenticationFailed, null);
        }

        if (!tokenScopes.Contains(requiredScope))
        {
            return new(GatewayTokenFailure.ScopeDenied, null);
        }

        return new(
            GatewayTokenFailure.None,
            new AuthenticatedDevice(
                payload.DeviceId,
                payload.TokenId,
                tokenScopes,
                payload.ExpiresAt));
    }

    private static string CreateToken(TokenPayload payload, string signingKey)
    {
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, TokenJsonOptions);
        var signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(signingKey),
            payloadBytes);
        return $"{Base64Url.EncodeToString(payloadBytes)}.{Base64Url.EncodeToString(signature)}";
    }

    private void RemoveExpiredNonces(DateTimeOffset now)
    {
        if (_usedNonces.Count < 1024)
        {
            return;
        }

        foreach (var (key, expiresAt) in _usedNonces)
        {
            if (expiresAt <= now)
            {
                _usedNonces.TryRemove(key, out _);
            }
        }
    }

    private sealed record TokenPayload(
        int ProtocolVersion,
        string DeviceId,
        string TokenId,
        DateTimeOffset IssuedAt,
        DateTimeOffset ExpiresAt,
        string[] Scopes);
}
