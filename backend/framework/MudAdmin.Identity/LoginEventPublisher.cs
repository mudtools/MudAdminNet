using Mediator;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Identity;

/// <summary>
/// 登录事件发布：成功/失败都写登录日志；写入失败只记录告警，绝不影响登录结果。
/// 各登录策略共用，避免五份相同的异常兜底实现。
/// </summary>
internal static partial class LoginEventPublisher
{
    public static async Task TryPublishAsync(
        IMediator mediator,
        IClientInfo clientInfo,
        AuthOptions options,
        TimeProvider timeProvider,
        ILogger logger,
        string? userName,
        string clientId,
        string status,
        string message)
    {
        try
        {
            await mediator.Publish(new LoginInfoEvent(
                userName,
                clientId,
                options.DefaultDeviceType,
                clientInfo.Ip,
                null,
                clientInfo.Browser,
                clientInfo.Os,
                status,
                message,
                timeProvider.GetUtcNow().UtcDateTime), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogWarning1(logger, ex, userName, status);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录日志写入失败（不影响登录结果）：user={UserName} status={Status}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string? userName, string status);
    }
}
