using System.Globalization;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>知识增强结果：上下文块、引用与「严格无命中短路」回复（三者同批产出）。</summary>
internal sealed record AiKnowledgeAugmentation(
    IReadOnlyList<AiChatHistoryMessage> Context,
    IReadOnlyList<AiChatCitation> Citations,
    string? NoHitReply);

/// <summary>
/// 知识检索阶段：多轮改写、Multi-Query 扩展、检索、作用域白名单断言与上下文重建、引用脱敏、
/// 无命中结论与降级容错。预览模式同样参与检索（草稿调试需要知识效果）。
/// </summary>
internal sealed partial class AiKnowledgeAugmenter(
    IEnumerable<IKnowledgeRetriever> knowledgeRetrievers,
    IEnumerable<IQueryCondenser> queryCondensers,
    IEnumerable<IQueryExpander> queryExpanders,
    IAiChatSessionStore sessionStore,
    IAiContentMasker contentMasker,
    IOptionsMonitor<AiOptions> options,
    ICurrentUser currentUser,
    ILogger<AiKnowledgeAugmenter> logger)
{
    private const string DefaultNoHitReply = "未在已绑定知识库中找到相关内容，请补充资料或换一种问法。";
    private const string KnowledgeNoHitReply = "未在本知识库中找到相关内容，请补充资料或换一种问法。";
    private const string DegradedNoHitReply = "该知识库已停用，暂时无法检索；请联系管理员重新启用后再试。";
    private const string NoHitGuidance = "未在知识库中检索到相关内容。请基于通用知识回答；如果可用工具能帮助获取信息，请继续调用工具。";

    /// <summary>
    /// 引用规范：随注入片段进 prompt，要求模型用 <c>[ID:n]</c> 标注来源，返回前由 <c>IAiCitationBinder</c> 重写并校验可见性。
    /// internal 便于单元测试精确核算知识上下文字符预算。
    /// </summary>
    internal const string CitationPromptSpec =
        "引用规范：① 涉及数字、时间、因果、比较、定义、引语、预测或争议性结论必须标注来源；"
        + "② 列举类回答逐项标注；③ 每句最多 4 个引用；"
        + "④ 引用格式只能写 [ID:n]，n 为上方片段编号（如 [ID:1]），严禁省略 ID 写成裸编号 [n]；"
        + "⑤ 只能引用上方注入的片段，不得引用未提供的资料，也不得编造编号。";

    /// <summary>执行本轮知识增强（作用域由智能体解析阶段裁决后传入）。</summary>
    public async Task<AiKnowledgeAugmentation> AugmentAsync(AiPublishedAgent agent, AiChatScope scope,
        AiTurnPreparedInput input, AiModelDescriptor model, CancellationToken ct)
    {
        var recall = scope.Config;
        // 库已停用/删除：本轮按无命中处理，不中断会话（库重新启用后下一轮自动恢复）
        if (scope.IsDegraded)
        {
            return new AiKnowledgeAugmentation([], [], DegradedNoHitReply);
        }

        if (scope.KnowledgeIds.Count == 0
            || !recall.RecallEnabled
            || string.IsNullOrWhiteSpace(input.UserContent))
        {
            return new AiKnowledgeAugmentation([], [], null);
        }

        var retriever = knowledgeRetrievers.FirstOrDefault();
        if (retriever is null)
        {
            Log.LogKnowledgeRetrievalUnavailable(logger, agent.AgentId, agent.AgentVersionId);
            return BuildNoHitResult(recall, scope);
        }

        // 改写所需的最近历史必须只读且不产生副作用（不写回、不重置上下文代际）
        var recentHistory = await LoadRecentTurnsForCondenseAsync(scope, input, ct);
        // 改写只替换检索问题，不进入 prompt（消息拼装仍用用户原文）。
        var retrievalQuestion = input.UserContent;
        var condenser = queryCondensers.FirstOrDefault();
        if (condenser is not null && recentHistory.Count > 0)
        {
            try
            {
                var condensed = await condenser.CondenseAsync(new QueryCondenseRequest(
                    model, input.UserContent, recentHistory,
                    options.CurrentValue.Rag.QueryCondenseMaxOutputChars), ct);
                if (condensed.Condensed && !string.IsNullOrWhiteSpace(condensed.Query))
                {
                    retrievalQuestion = condensed.Query;
                    AiKnowledgeMetrics.QueryCondensedCount.Add(1);
                }
                else
                {
                    AiKnowledgeMetrics.QueryCondenseFallbackCount.Add(1);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 实现契约要求「绝不抛出」，这里再兜一层：任何异常都退化为原问题。
                AiKnowledgeMetrics.QueryCondenseFallbackCount.Add(1);
                Log.LogQueryCondenseFailed(logger, ex, agent.AgentId);
            }
        }

        // Multi-Query 扩展在对话侧生成（这里才有聊天模型），变体经请求传给检索侧做多向量召回。
        var alternativeQueries = await ExpandQueriesAsync(model, retrievalQuestion, ct);

        AiKnowledgeRetrievalResult retrieved;
        try
        {
            retrieved = await retriever.RetrieveAsync(new AiKnowledgeRetrievalRequest(
                currentUser.UserId ?? 0,
                agent.AgentId,
                agent.AgentVersionId,
                retrievalQuestion,
                scope.KnowledgeIds,
                recall,
                MaxContextChars: agent.Config.Orchestration.MaxContextChars,
                AlternativeQueries: alternativeQueries), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 运行期知识不可用（停用、模型下线、向量服务抖动）按无命中降级，避免击穿整条对话
            Log.LogKnowledgeRetrievalFailed(logger, ex, agent.AgentId, agent.AgentVersionId,
                string.Join(",", scope.KnowledgeIds));
            return BuildNoHitResult(recall, scope);
        }

        // 作用域白名单断言：知识库作用域只允许本库；智能体作用域只允许发布快照绑定的库集合。
        // 必须在构建上下文之前完成，并按引用白名单重建上下文——只删引用会让越界原文继续进 prompt。
        var allowedKnowledgeIds = string.Equals(scope.Kind, AiChatScopeKinds.Knowledge, StringComparison.Ordinal)
            ? new HashSet<long> { scope.ScopeId }
            : new HashSet<long>(scope.KnowledgeIds);
        var violations = 0;
        var citations = new List<AiChatCitation>(retrieved.Citations.Count);
        var bodies = new List<string?>(retrieved.Citations.Count);
        for (var index = 0; index < retrieved.Citations.Count; index++)
        {
            var citation = retrieved.Citations[index];
            if (!allowedKnowledgeIds.Contains(citation.KnowledgeId))
            {
                violations++;
                continue;
            }
            citations.Add(citation with
            {
                KnowledgeName = await contentMasker.MaskAsync(citation.KnowledgeName, ct),
                FileName = await contentMasker.MaskAsync(citation.FileName, ct),
                Snippet = await contentMasker.MaskAsync(citation.Snippet, ct)
            });
            bodies.Add(retrieved.ContextBlocks is { } blocks && index < blocks.Count
                ? blocks[index].Body
                : null);
        }

        if (violations > 0)
        {
            AiKnowledgeMetrics.ScopeViolationCount.Add(violations);
            Log.LogScopeViolation(logger, scope.Kind, allowedKnowledgeIds.Count, violations);
        }

        if (citations.Count == 0)
        {
            return BuildNoHitResult(recall, scope);
        }

        // 按保留下来的引用重排上下文块并重新编号 [ID:N]（模型按此输出引用标记）；
        // 缺少正文块时无法保证原文不残留，直接按无命中处理。
        if (bodies.Any(body => body is null))
        {
            Log.LogScopeViolationRebuildUnavailable(logger, scope.Kind, allowedKnowledgeIds.Count);
            return BuildNoHitResult(recall, scope);
        }

        var contextText = new StringBuilder("<knowledge_context>");
        for (var index = 0; index < citations.Count; index++)
        {
            var citation = citations[index];
            contextText.Append(CultureInfo.InvariantCulture, $"[ID:{index + 1}] 知识库：{citation.KnowledgeName}；文件：{citation.FileName}\n")
                .Append(bodies[index]).Append('\n');
        }
        contextText.Append("</knowledge_context>\n").Append(CitationPromptSpec);
        return new AiKnowledgeAugmentation(
            [new AiChatHistoryMessage("system", await contentMasker.MaskAsync(contextText.ToString(), ct))],
            citations, null);
    }

    /// <summary>
    /// 只读最近 N 轮供多轮查询改写：仅在确实检索 + 改写开关开启 + 改写器已注册时发查询；
    /// 读失败只告警并退化为无历史，不阻断对话。
    /// </summary>
    private async Task<IReadOnlyList<ConversationTurn>> LoadRecentTurnsForCondenseAsync(AiChatScope scope,
        AiTurnPreparedInput input, CancellationToken ct)
    {
        var rag = options.CurrentValue.Rag;
        if (queryCondensers.FirstOrDefault() is null || !rag.QueryCondenseEnabled)
        {
            return [];
        }

        var recall = scope.Config;
        if (scope.KnowledgeIds.Count == 0 || !recall.RecallEnabled || string.IsNullOrWhiteSpace(input.UserContent))
        {
            return [];
        }

        var maxTurns = Math.Clamp(rag.QueryCondenseMaxHistoryTurns, 1, 10);
        try
        {
            // GetTurnsAsync 只读、只取当前上下文代际、不写回；limit 为消息条数（一轮 = user + assistant）。
            var result = await sessionStore.GetTurnsAsync(currentUser.UserId ?? 0, input.SessionId, null,
                maxTurns * 2, ct);
            if (result.Turns.Count == 0)
            {
                return [];
            }

            return result.Turns
                .Select(turn => new ConversationTurn(turn.Role, turn.Content))
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogRecentTurnsLoadFailed(logger, ex, input.SessionId);
            return [];
        }
    }

    /// <summary>
    /// Multi-Query：按 <c>Ai:Rag:QueryExpandEnabled</c> 生成语义等价变体做多向量召回；
    /// 开关关闭/扩展器未注册/返回空/调用失败一律退化为 <c>null</c>，变体不进 prompt。
    /// </summary>
    private async Task<IReadOnlyList<string>?> ExpandQueriesAsync(AiModelDescriptor model, string question,
        CancellationToken ct)
    {
        var rag = options.CurrentValue.Rag;
        var expander = queryExpanders.FirstOrDefault();
        if (expander is null || !rag.QueryExpandEnabled)
        {
            return null;
        }

        try
        {
            var expanded = await expander.ExpandAsync(new QueryExpandRequest(
                model, question, Math.Clamp(rag.QueryExpandMaxVariants, 1, 10)), ct);
            if (expanded.Expanded && expanded.Queries.Count > 0)
            {
                AiKnowledgeMetrics.QueryExpandedCount.Add(1);
                return expanded.Queries;
            }

            AiKnowledgeMetrics.QueryExpandFallbackCount.Add(1);
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AiKnowledgeMetrics.QueryExpandFallbackCount.Add(1);
            Log.LogQueryExpandFailed(logger, ex, model.ModelKey);
            return null;
        }
    }

    /// <summary>无命中结论：严格模式给出短路回复；非严格模式注入引导语继续走模型。</summary>
    private static AiKnowledgeAugmentation BuildNoHitResult(AiAgentKnowledgeConfig recall, AiChatScope scope)
    {
        if (recall.StrictNoHit)
        {
            return new AiKnowledgeAugmentation([], [], ResolveNoHitReply(recall, scope));
        }

        return new AiKnowledgeAugmentation([new AiChatHistoryMessage("system", NoHitGuidance)], [], null);
    }

    /// <summary>
    /// 严格无命中的可见话术：智能体自定义优先，否则按作用域类型取默认文案。
    /// prefetch 在准备阶段、agentic 在终帧短路处共用，避免两处文案分叉。
    /// </summary>
    internal static string ResolveNoHitReply(AiAgentKnowledgeConfig recall, AiChatScope scope)
        => string.IsNullOrWhiteSpace(recall.NoHitReply)
            ? (string.Equals(scope.Kind, AiChatScopeKinds.Knowledge, StringComparison.Ordinal)
                ? KnowledgeNoHitReply
                : DefaultNoHitReply)
            : recall.NoHitReply;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 知识检索模块未启用（agentId={AgentId}, versionId={VersionId}）")]
        public static partial void LogKnowledgeRetrievalUnavailable(ILogger logger, long agentId, long versionId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 知识检索失败，已按无命中降级（agentId={AgentId}, versionId={VersionId}, knowledgeIds={KnowledgeIds}）")]
        public static partial void LogKnowledgeRetrievalFailed(ILogger logger, Exception exception,
            long agentId, long versionId, string knowledgeIds);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 知识作用域越界（kind={Kind}, allowed={Allowed}, violations={Violations}）")]
        public static partial void LogScopeViolation(ILogger logger, string kind, int allowed, long violations);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 知识作用域越界且缺少正文块，已按无命中降级（kind={Kind}, allowed={Allowed}）")]
        public static partial void LogScopeViolationRebuildUnavailable(ILogger logger, string kind, int allowed);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 多轮查询改写失败，已退回原问题（agentId={AgentId}）")]
        public static partial void LogQueryCondenseFailed(ILogger logger, Exception exception, long agentId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI Multi-Query 扩展失败，本次不做多向量召回（modelKey={ModelKey}）")]
        public static partial void LogQueryExpandFailed(ILogger logger, Exception exception, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 改写用最近历史读取失败，本次按无历史改写（sessionId={SessionId}）")]
        public static partial void LogRecentTurnsLoadFailed(ILogger logger, Exception exception, string sessionId);
    }
}
