using Microsoft.Extensions.Logging;

using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;

/// <summary>
/// 生产端异常后的兜底收口：尽力置 Failed，失败仅告警（不改变已发生的副作用）。
/// 从生命周期主流程抽出，保持收口路径短且失败兜底口径单点。
/// </summary>
internal static partial class AiWorkflowRunFailureSupport
{
    /// <summary>尽力把运行收口为 Failed；收口自身失败只记日志。</summary>
    public static async Task TryMarkFailedAsync(IAiWorkflowRunStore runs, TimeProvider clock,
        ILogger logger, SysAiWorkflowRun run, string code, string message)
    {
        try
        {
            message = message.Length > SysAiWorkflowRun.ErrorMessageMaxLength
                ? message[..SysAiWorkflowRun.ErrorMessageMaxLength]
                : message;

            await runs.CompleteAsync(run.Id, MudAdmin.Api.Contracts.AI.AiWorkflowRunStatuses.Failed,
                code, message, run.UsedNodes, run.UsedTokens, null, clock.GetUtcNow().UtcDateTime, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception fallback)
        {
            Log.LogFallbackFailed(logger, fallback, run.Id);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "编排运行异常兜底收口失败：runId={RunId}")]
        public static partial void LogFallbackFailed(ILogger logger, Exception exception, long runId);
    }
}
