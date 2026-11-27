using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Notifications.Push;

/// <summary>按设备平台路由原生推送；未知平台或供应商未配置时安全跳过，不自动重试。</summary>
public sealed class NativePushSenderRouter(
    IOptionsMonitor<NativePushOptions> options,
    FcmPushSender fcmSender,
    ApnsPushSender apnsSender) : INativePushSender
{
    public Task<IReadOnlyList<NativePushTarget>> SendAsync(
        NativePushTarget target,
        NativePushMessage message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(message);

        if (!options.CurrentValue.Enabled)
        {
            return Task.FromResult<IReadOnlyList<NativePushTarget>>([]);
        }

        var platform = target.Platform?.Trim();
        if (string.Equals(platform, "android", StringComparison.OrdinalIgnoreCase))
        {
            return fcmSender.SendAsync(target, message, ct);
        }

        if (string.Equals(platform, "ios", StringComparison.OrdinalIgnoreCase))
        {
            return apnsSender.SendAsync(target, message, ct);
        }

        return Task.FromResult<IReadOnlyList<NativePushTarget>>([]);
    }
}