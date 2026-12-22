using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 记忆召回阶段（旁路增强）：部署/智能体开关任一关闭即跳过，失败或超时按无记忆继续；
/// 内容过敏感词掩码后以单条 system 消息注入，不作为历史轮次落库；预览模式不召回长期记忆。
/// </summary>
internal sealed partial class AiMemoryAugmenter(
    IEnumerable<IAiAgentMemoryRetriever> memoryRetrievers,
    IAiContentMasker contentMasker,
    IEnumerable<IAiPromptSlotProvider> promptSlotProviders,
    IOptionsMonitor<AiOptions> options,
    ICurrentUser currentUser,
    ILogger<AiMemoryAugmenter> logger)
{
    /// <summary>槽位注册表全部缺失时的最终兜底正文（正常部署必能取到内置正文）。</summary>
    private const string FallbackWrapper = "以下是关于该用户的历史记忆，仅供理解背景使用：";

    /// <summary>召回并包装本轮记忆上下文；预览模式直接返回空集合。</summary>
    public async Task<IReadOnlyList<AiChatHistoryMessage>> AugmentAsync(AiPublishedAgent agent,
        AiTurnPreparedInput input, CancellationToken ct)
    {
        if (input.Preview)
        {
            // 调试场景不应把用户历史记忆带入，也无「记忆落库」语义
            return [];
        }

        var settings = options.CurrentValue.Memory;
        if (!settings.Enabled || agent.Config.Basic?.Memory is { Enabled: false })
        {
            return [];
        }

        var userId = currentUser.UserId ?? 0;
        if (userId <= 0)
        {
            return [];
        }

        var retriever = memoryRetrievers.FirstOrDefault();
        if (retriever is null)
        {
            return [];
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var recalls = await retriever.RecallAsync(new AiMemoryRecallRequest(
                userId,
                agent.AgentId > 0 ? agent.AgentId : null,
                input.UserContent,
                Math.Max(1, settings.MaxRecall),
                settings.MinScore), ct);
            AiChatMetrics.OnMemoryRecall(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                recalls.Count > 0 ? "hit" : "miss");
            if (recalls.Count == 0)
            {
                return [];
            }

            var lines = new List<string>(recalls.Count);
            foreach (var recall in recalls)
            {
                lines.Add($"- [{recall.MemoryType}] {await contentMasker.MaskAsync(recall.Content, ct)}");
            }

            // 包装措辞走平台槽位（缺失/熔断回退内置正文）；只影响表述，不改变召回与排序。
            var provider = promptSlotProviders.FirstOrDefault();
            var wrapper = (provider is null ? null : await provider.ResolveAsync(AiPromptSlots.MemoryRecall, ct))
                ?? AiPromptSlots.BuiltIn(AiPromptSlots.MemoryRecall);
            if (string.IsNullOrWhiteSpace(wrapper))
            {
                wrapper = FallbackWrapper;
            }

            return [new AiChatHistoryMessage("system", $"{wrapper.Trim()}\n{string.Join('\n', lines)}")];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AiChatMetrics.OnMemoryRecall(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, "failed");
            Log.LogMemoryRecallFailed(logger, ex, agent.AgentId);
            return [];
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 长期记忆召回失败，本轮按无记忆继续（agentId={AgentId}）")]
        public static partial void LogMemoryRecallFailed(ILogger logger, Exception exception, long agentId);
    }
}
