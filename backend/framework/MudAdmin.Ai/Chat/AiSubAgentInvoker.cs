using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Ai.Chat;

/// <summary>
/// 子智能体调用端口实现（PRD-23 §3.1）：解析会话链路内的 <see cref="MafAiChatClient"/> 并委托执行。
/// <para>
/// 通过 <see cref="IServiceProvider"/> 延迟取用而非构造注入，是为了打断
/// 「MafAiChatClient → AiToolCatalog → IAiSubAgentInvoker → MafAiChatClient」的构造环：
/// 真正执行时两者都已构造完成，取到的即同一作用域实例。
/// </para>
/// </summary>
public sealed partial class AiSubAgentInvoker(IServiceProvider serviceProvider, ILogger<AiSubAgentInvoker> logger)
    : IAiSubAgentInvoker
{
    public async Task<AiSubAgentResult> InvokeAsync(AiPublishedAgent subAgent, string input, string threadId,
        AiSubAgentCallContext context, CancellationToken ct = default)
    {
        var client = serviceProvider.GetRequiredService<MafAiChatClient>();
        try
        {
            return await client.InvokeSubAgentAsync(subAgent, input, threadId, context, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AiChatException)
        {
            // 深度/不可用等治理错误保持业务码，由工具护栏转成结构化错误信封
            throw;
        }
        catch (Exception ex)
        {
            Log.LogSubAgentInvokeFailed(logger, ex, subAgent.AgentId);
            return new AiSubAgentResult($"子智能体「{subAgent.Name}」调用失败：{ex.Message}", 0, 0);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "子智能体{SubAgentId}调用失败，降级为空结果")]
        public static partial void LogSubAgentInvokeFailed(ILogger logger, Exception exception, long subAgentId);
    }
}
