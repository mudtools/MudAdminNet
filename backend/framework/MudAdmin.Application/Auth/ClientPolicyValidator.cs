using MudAdmin.Api.Contracts.Directory;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Auth;

/// <summary>客户端登录策略统一校验，五种授权方式与入口兑换共用。</summary>
public static class ClientPolicyValidator
{
    public static ClientPolicy RequireEnabled(ClientPolicy? policy, string clientId)
        => policy is { Enabled: true }
            ? policy
            : throw new ServiceException(ErrorCodes.ClientDisabled, "客户端不存在或已停用");

    public static void Validate(ClientPolicy policy, string grantType, string? deviceType, string? clientVersion,
        string? clientIp = null, string? requestPath = null)
    {
        ValidateRequest(policy, clientIp, requestPath);
        if (!policy.GrantTypes.Contains(grantType, StringComparer.OrdinalIgnoreCase))
        {
            throw new ServiceException(ErrorCodes.ClientDisabled, "当前客户端不支持该授权方式");
        }

        var expectedDevice = policy.DeviceType.Trim().ToLowerInvariant();
        var actualDevice = string.IsNullOrWhiteSpace(deviceType) ? expectedDevice : deviceType.Trim().ToLowerInvariant();
        if (!string.Equals(expectedDevice, actualDevice, StringComparison.Ordinal))
        {
            throw new ServiceException(ErrorCodes.ClientDisabled, "客户端设备类型不匹配");
        }

        if (!string.IsNullOrWhiteSpace(policy.MinClientVersion)
            && !IsVersionAtLeast(clientVersion, policy.MinClientVersion))
        {
            throw new ServiceException(ErrorCodes.VersionUnsupported, "客户端版本过低，请升级后重试");
        }

        if (policy.ActiveTimeout <= 0 || policy.Timeout <= 0 || policy.ActiveTimeout > policy.Timeout)
        {
            throw new ServiceException(ErrorCodes.ClientDisabled, "客户端超时配置无效");
        }
    }

    public static void ValidateRequest(ClientPolicy policy, string? clientIp, string? requestPath)
    {
        if (!ClientPolicyRules.MatchAnyIp(policy.IpWhitelist, clientIp))
        {
            throw new ServiceException(ErrorCodes.ClientDisabled, "非法请求，客户端IP不在白名单");
        }
        if (!ClientPolicyRules.MatchAnyPath(policy.AccessPaths, requestPath ?? string.Empty))
        {
            throw new ServiceException(ErrorCodes.ClientDisabled, "非法请求，客户端无该接口访问权限");
        }
    }

    private static bool IsVersionAtLeast(string? current, string minimum)
    {
        if (!TryParseVersion(current, out var actual) || !TryParseVersion(minimum, out var required))
        {
            return false;
        }
        return actual >= required;
    }

    private static bool TryParseVersion(string? value, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim().Split('+', 2)[0].Split('-', 2)[0];
        if (!Version.TryParse(normalized, out var parsed))
        {
            return false;
        }
        version = parsed;
        return true;
    }
}
