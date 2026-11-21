using System.Net.Http.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Events;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Integration.Workflow;

/// <summary>
/// 跨栈回调出站适配器（docs §5.6/R16）：.NET 流程状态变化 → HTTP POST 给 Java 侧车。
/// 幂等：请求头携带稳定事件键（实例 + 状态 + 节点 + 发生时刻），Java 侧按事件键去重；
/// 可靠性：命名 HttpClient 挂标准弹性管道（重试/超时），重复投递由事件键兜底。
/// 未启用时零开销；投递失败只告警，绝不影响本地事务（业务回写以本端为准）。
/// </summary>
public sealed partial class WorkflowSidecarPublisher(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<WorkflowCallbackOptions> options,
    ILogger<WorkflowSidecarPublisher> logger) : IProcessEventPublisher
{
    /// <summary>命名 HttpClient</summary>
    public const string HttpClientName = "workflow-callback";

    public async Task PublishAsync(ProcessEventSnapshot snapshot, CancellationToken ct = default)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.SidecarUrl))
        {
            return;
        }

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.SidecarUrl)
            {
                Content = JsonContent.Create(snapshot)
            };
            request.Headers.TryAddWithoutValidation(WorkflowCallbackHeaders.EventKey, BuildEventKey(snapshot));
            if (!string.IsNullOrWhiteSpace(settings.Secret))
            {
                request.Headers.TryAddWithoutValidation(WorkflowCallbackHeaders.Secret, settings.Secret);
            }

            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                Log.LogWarning1(logger, (int)response.StatusCode, snapshot.InstanceId, snapshot.FlowStatus);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 跨栈回写是最终一致的旁路：失败只记日志，本地事务不受影响
            Log.LogWarning2(logger, ex, snapshot.InstanceId, snapshot.FlowStatus);
        }
    }

    /// <summary>稳定事件键（Java 侧按此去重）</summary>
    public static string BuildEventKey(ProcessEventSnapshot snapshot)
        => string.Join(':', snapshot.InstanceId.ToString(),
            snapshot.FlowStatus,
            snapshot.NodeCode ?? "-",
            snapshot.OccurredAt?.ToUniversalTime().Ticks.ToString() ?? "0");

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "流程事件回调失败：status={Status} instance={InstanceId} flowStatus={FlowStatus}")]
        public static partial void LogWarning1(ILogger logger, int status, long instanceId, string flowStatus);

        [LoggerMessage(Level = LogLevel.Warning, Message = "流程事件回调异常：instance={InstanceId} flowStatus={FlowStatus}")]
        public static partial void LogWarning2(ILogger logger, Exception exception, long instanceId, string flowStatus);

    }
}
