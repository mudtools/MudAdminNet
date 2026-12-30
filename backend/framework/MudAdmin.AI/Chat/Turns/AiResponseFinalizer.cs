using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 回答后处理：正文掩码、引用绑定（失败保留原答案）、推荐问题（失败静默）、思考落库副本口径。
/// 流式增量掩码由引擎持有滑窗会话，本类只处理完整文本与最终裁决。
/// </summary>
internal sealed partial class AiResponseFinalizer(
    IAiContentMasker contentMasker,
    IEnumerable<IAiCitationBinder> citationBinders,
    IEnumerable<IAiQuestionRecommender> questionRecommenders,
    IOptionsMonitor<AiOptions> options,
    ICurrentUser currentUser,
    ILogger<AiResponseFinalizer> logger,
    IEnumerable<IAiSentenceCitationAnnotator> sentenceAnnotators,
    IEnumerable<IAiClaimFilter> claimFilters,
    IEnumerable<IAiCitationAudit> citationAudits) : IAiResponseFinalizer
{
    private static readonly Regex BareCitationRegex = ValidationPatterns.BareCitationMarker();

    /// <summary>完整文本掩码（用户输入、非流式回答、无命中回复等）。</summary>
    public Task<string> MaskAsync(string content, CancellationToken ct)
        => contentMasker.MaskAsync(content, ct);

    /// <summary>开启流式掩码滑窗（跨帧词不漏掩码），由引擎在每次尝试独立持有。</summary>
    public Task<IAiStreamingMask> StartStreamingMaskAsync(CancellationToken ct)
        => contentMasker.StartAsync(ct);

    /// <summary>
    /// 非流式回答定稿：先掩码再绑定引用；绑定失败保留原答案与原引用，不中断会话。
    /// </summary>
    public async Task<(string Answer, IReadOnlyList<AiChatCitation> Citations)> FinalizeAnswerAsync(
        AiTurnPreparation preparation, string answer, CancellationToken ct, AiRetrievalLedger? retrieval = null)
    {
        var masked = await contentMasker.MaskAsync(answer, ct);
        // 引用来源按模式二选一：prefetch 用准备阶段注入的 ContextBlocks；agentic 用本轮账本重建 injected，
        // 后续统一走既有 BindAsync（作用域/可见性/Ready/Enabled 由绑定层回库复核），不复制第二套编号逻辑。
        var citations = ResolveCitations(preparation, retrieval);
        // Claim Filter 先于句级归因：低相关句在此被改写/删除，避免无证据句子再拿到自动引用。
        // Warning 提示在归因与引用绑定之后再追加，避免提示文案本身被句级归因挂上引用。
        var filtered = masked;
        IReadOnlyList<string> claimWarnings = [];
        var claimFilter = claimFilters.FirstOrDefault();
        if (claimFilter is not null && citations.Count > 0)
        {
            try
            {
                var result = await claimFilter.FilterAsync(
                    new AiClaimFilterRequest(currentUser.UserId ?? 0, masked, citations), ct);
                filtered = result.Answer;
                if (result.WarningList.Count > 0)
                {
                    claimWarnings = [.. result.WarningList];
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogClaimFilterFailed(logger, ex);
            }
        }

        // 句级归因只产出候选 marker，后续统一由引用绑定层回库校验与重写。
        var annotated = filtered;
        var annotator = sentenceAnnotators.FirstOrDefault();
        if (annotator is not null && citations.Count > 0)
        {
            try
            {
                annotated = await annotator.AnnotateAsync(
                    new AiSentenceCitationRequest(currentUser.UserId ?? 0, filtered, citations), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogSentenceAnnotationFailed(logger, ex);
            }
        }

        var binder = citationBinders.FirstOrDefault();
        if (binder is null || citations.Count == 0)
        {
            // 本轮无注入证据时，模型模仿历史留下的裸 [k] 无对应片段，直接剥离避免残留不可点击的死引用
            var cleaned = citations.Count == 0
                ? BareCitationRegex.Replace(annotated, string.Empty)
                : annotated;
            return (ApplyClaimWarnings(cleaned, claimWarnings), citations);
        }

        try
        {
            var bound = await binder.BindAsync(new AiCitationBindRequest(annotated, currentUser.UserId ?? 0, citations),
                ct);
            return (ApplyClaimWarnings(bound.Answer, claimWarnings), bound.Citations);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogCitationBindFailed(logger, ex, preparation.SessionId);
            return (ApplyClaimWarnings(annotated, claimWarnings), citations);
        }
    }

    /// <summary>
    /// 定稿 + 只读引用审计：在掩码/绑定/归因之后核验每个 <c>[k]</c> 的支撑句能否在源 Chunk 定位；
    /// warn（默认）原样返回，strict 仅剔除未核实标记与对应引用并保留审计计数。审计失败不阻断下发，按未审计处理。
    /// </summary>
    public async Task<(string Answer, IReadOnlyList<AiChatCitation> Citations, AiCitationAuditSummary? Audit)>
        FinalizeAnswerWithAuditAsync(AiTurnPreparation preparation, string answer, CancellationToken ct,
            AiRetrievalLedger? retrieval = null)
    {
        var (boundAnswer, boundCitations) = await FinalizeAnswerAsync(preparation, answer, ct, retrieval);
        var settings = options.CurrentValue.Rag.CitationAudit;
        var auditor = citationAudits.FirstOrDefault();
        if (!settings.Enabled || auditor is null || boundCitations.Count == 0)
        {
            return (boundAnswer, boundCitations, null);
        }

        try
        {
            var audit = await auditor.AuditAsync(boundAnswer, boundCitations, settings.Mode, ct);
            var mode = AiCitationAuditModes.Normalize(settings.Mode);
            if (mode != AiCitationAuditModes.Strict || audit.Items.Count == 0)
            {
                return (boundAnswer, boundCitations, audit.Summary);
            }

            var (downgraded, kept) = AiCitationAuditDowngrade.Apply(boundAnswer, boundCitations, audit, mode);
            return (downgraded, kept, audit.Summary);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogCitationAuditFailed(logger, ex);
            return (boundAnswer, boundCitations, null);
        }
    }

    /// <summary>把无证据断言提示追加到定稿答案末尾；无提示时原样返回。</summary>
    private static string ApplyClaimWarnings(string answer, IReadOnlyList<string> warnings)
        => warnings.Count == 0 ? answer : AppendWarningNotice(answer, warnings);

    /// <summary>
    /// 把无证据断言提示追加到答案末尾（Warning 档专用）：只增提示、不改写正文，
    /// 保证提示与答案边界清晰、可回溯到 Claim Filter 结果。
    /// </summary>
    private static string AppendWarningNotice(string answer, IReadOnlyList<string> warnings)
    {
        var builder = new System.Text.StringBuilder(answer.Length + warnings.Count * 48 + 64);
        builder.Append(answer).AppendLine().AppendLine("---");
        builder.AppendLine("以下表述未在检索资料中找到充分依据，请谨慎参考：");
        foreach (var warning in warnings)
        {
            builder.Append("- ").AppendLine(warning);
        }

        return builder.ToString();
    }

    /// <summary>
    /// 按模式解析引用全集：agentic 取账本快照（按 [ID:n] 升序重建 injected，片段在工具源内已脱敏）；
    /// prefetch 保持准备阶段注入的引用，两条路径互不复用。
    /// </summary>
    private static IReadOnlyList<AiChatCitation> ResolveCitations(AiTurnPreparation preparation,
        AiRetrievalLedger? retrieval)
    {
        if (retrieval is null
            || !string.Equals(preparation.RetrievalMode, AiRetrievalModes.Agentic, StringComparison.Ordinal))
        {
            return preparation.Citations;
        }

        return retrieval.Snapshot()
            .Select(entry => new AiChatCitation(entry.KnowledgeId, entry.KnowledgeName, entry.DocumentId,
                entry.FileName, entry.ChunkId, entry.ChunkNo, entry.Snippet, entry.Score, entry.DocumentCode))
            .ToArray();
    }

    /// <summary>思考内容掩码；空内容返回 null。</summary>
    public async Task<string?> MaskReasoningAsync(string? reasoning, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reasoning))
        {
            return null;
        }

        return await contentMasker.MaskAsync(reasoning, ct);
    }

    /// <summary>
    /// 推荐问题：部署开关 + 智能体开关取 AND，主回答成功后才生成；
    /// 无命中短路、空回答或失败一律静默为空，不占配额。
    /// </summary>
    public async Task<IReadOnlyList<string>> RecommendAsync(AiTurnPreparation preparation, AiModelDescriptor model,
        string answer, CancellationToken ct)
    {
        if (!options.CurrentValue.Recommendation.Enabled
            || preparation.NoHitReply is not null
            || string.IsNullOrWhiteSpace(answer))
        {
            return [];
        }

        var recommend = preparation.Agent.Config.Basic?.QuestionRecommend;
        if (recommend is { Enabled: false })
        {
            return [];
        }

        var recommender = questionRecommenders.FirstOrDefault();
        if (recommender is null)
        {
            return [];
        }

        try
        {
            return await recommender.RecommendAsync(new AiQuestionRecommendRequest(model,
                preparation.UserContent, answer, recommend?.Prompt), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogRecommendationFailed(logger, ex);
            return [];
        }
    }

    /// <summary>思考是否落库：默认落库（历史回放需要）；关闭时返回空，开启时按上限截断（只截落库副本，不影响下发）。</summary>
    public string? PersistableReasoning(string? reasoning)
    {
        var settings = options.CurrentValue.Reasoning;
        if (!settings.Persist || string.IsNullOrWhiteSpace(reasoning))
        {
            return null;
        }

        return reasoning.Length <= settings.MaxPersistChars
            ? reasoning
            : reasoning[..settings.MaxPersistChars];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "引用绑定失败，保留原答案与检索引用（sessionId={SessionId}）")]
        public static partial void LogCitationBindFailed(ILogger logger, Exception exception, string sessionId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "推荐问题生成失败，本轮不下发")]
        public static partial void LogRecommendationFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "句级引用归因失败，按原文进入引用绑定")]
        public static partial void LogSentenceAnnotationFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim Filter 失败，按原文进入句级归因")]
        public static partial void LogClaimFilterFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "引用审计失败，按未审计正文与绑定下发（不计审计摘要）")]
        public static partial void LogCitationAuditFailed(ILogger logger, Exception exception);
    }
}
