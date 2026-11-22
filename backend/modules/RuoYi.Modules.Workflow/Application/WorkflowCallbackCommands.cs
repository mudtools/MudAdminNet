using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Commands;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 跨栈流程事件回调（Java 侧车 → .NET，docs §5.6/R16）：
/// 过渡期 Java 流程引擎仍是权威，ProcessEvent 经 HTTP 回调到本端点 → 回写 .NET 业务单据状态。
/// 幂等：事件键 + Redis SETNX（幂等窗口可配），重复投递直接确认不重复回写。
/// 安全：共享密钥（Header）+ 定长比较；未配置密钥且未显式放行时一律拒绝，防伪造事件。
/// </summary>
public sealed record WorkflowCallbackCommand(ProcessCallbackBo Body, string? SuppliedSecret)
    : ICommand<bool>, ITransactionalCommand;

/// <summary>回调处理：密钥校验 → 状态合法性 → 事件键幂等 → 广播业务回写</summary>
public sealed partial class WorkflowCallbackCommandHandler(
    IFlowStatusBroadcaster broadcaster,
    ICacheStore cache,
    IOptionsMonitor<WorkflowCallbackOptions> options,
    ILogger<WorkflowCallbackCommandHandler> logger)
    : ICommandHandler<WorkflowCallbackCommand, bool>
{
    /// <summary>幂等键前缀</summary>
    public const string IdempotencyKeyPrefix = "workflow:callback:";

    public async ValueTask<bool> Handle(WorkflowCallbackCommand command, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        var body = command.Body;

        if (!settings.AllowAnonymous)
        {
            if (string.IsNullOrWhiteSpace(settings.Secret) || !SecretEquals(settings.Secret, command.SuppliedSecret))
            {
                throw new ServiceException("非法的工作流回调请求");
            }
        }

        if (string.IsNullOrWhiteSpace(body.BusinessId))
        {
            throw new DomainException("业务id不能为空");
        }
        if (string.IsNullOrWhiteSpace(body.FlowStatus))
        {
            throw new DomainException("流程状态不能为空");
        }

        var status = body.FlowStatus.Trim().ToLowerInvariant();
        if (Array.IndexOf(WorkflowStatus.Running, status) < 0
            && Array.IndexOf(WorkflowStatus.Finished, status) < 0)
        {
            throw new DomainException($"未知的流程状态[{body.FlowStatus}]");
        }

        var eventKey = string.IsNullOrWhiteSpace(body.EventKey)
            ? string.Join(':', body.InstanceId?.ToString(CultureInfo.CurrentCulture) ?? "-", body.BusinessId, status, body.NodeCode ?? "-")
            : body.EventKey!.Trim();

        var idempotencyKey = IdempotencyKeyPrefix + eventKey;
        var acquired = await cache.SetIfNotExistsAsync(
            idempotencyKey,
            "1",
            TimeSpan.FromHours(Math.Max(1, settings.IdempotencyHours)), cancellationToken);
        if (!acquired)
        {
            Log.LogInformation1(logger, eventKey, body.BusinessId);
            return false;
        }

        try
        {
            await broadcaster.BroadcastAsync(body.BusinessId!, status, cancellationToken);
        }
        catch
        {
            // 业务回写随事务回滚：同步释放幂等键，避免重投被误判为"已处理"而丢事件
            try
            {
                await cache.RemoveAsync(idempotencyKey, CancellationToken.None);
            }
            catch (Exception cleanupEx)
            {
                Log.LogWarning1(logger, cleanupEx, eventKey);
            }

            throw;
        }

        Log.LogInformation2(logger, body.BusinessId, status, eventKey);
        return true;
    }

    /// <summary>定长比较，避免密钥泄露时序特征</summary>
    private static bool SecretEquals(string expected, string? supplied)
    {
        if (string.IsNullOrEmpty(supplied))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        return expectedBytes.Length == suppliedBytes.Length
               && CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "重复的流程回调已忽略：eventKey={EventKey} businessId={BusinessId}")]
        public static partial void LogInformation1(ILogger logger, string eventKey, string businessId);

        [LoggerMessage(Level = LogLevel.Information, Message = "流程回调已处理：businessId={BusinessId} status={Status} eventKey={EventKey}")]
        public static partial void LogInformation2(ILogger logger, string businessId, string status, string eventKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "释放回调幂等键失败：eventKey={EventKey}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string eventKey);

    }
}
