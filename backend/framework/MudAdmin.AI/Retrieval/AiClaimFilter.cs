using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Serialization;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 答案 Claim Filter：逐句与本轮注入证据做相关性判定，低相关句改写为
/// 「根据资料无法确认」；删除比例超过护栏时整答案回退。
/// <para>
/// <b>门控</b>：总开关 <c>Ai:Rag:ClaimFilterEnabled</c> 默认关闭，且需要库级开关
/// （或后续智能体模式）通过 <see cref="IAiKnowledgeClaimFilterScope"/> 显式启用。
/// </para>
/// <para>
/// <b>失败语义</b>：未配置模型 / 调用超时 / 输出不可解析一律返回原答案（不抛业务异常），
/// 仅调用方自身取消时随主流程终止。判定按 <c>ClaimReview</c> 场景落一行用量，写失败只告警。
/// </para>
/// </summary>
public sealed partial class AiClaimFilter(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    IOptions<AiRagOptions> ragOptions,
    ILoggerFactory loggerFactory,
    IEnumerable<IAiKnowledgeClaimFilterScope> claimFilterScopes,
    IAiUsageRecorder? usageRecorder = null) : IAiClaimFilter
{
    /// <summary>低相关句改写文案；整答案回退复用同一文案。</summary>
    internal const string UncertainText = "根据资料无法确认";

    /// <summary>参与判定的最短句子字符数；更短的语气词/标题碎片不改写。</summary>
    internal const int MinSentenceChars = 8;

    /// <summary>单条证据片段进入判定的最大字符数，超出截断（控制 prompt 体积）。</summary>
    internal const int MaxEvidenceCharsPerSnippet = 2_000;

    /// <summary>Warning 档下单次最多产出的无证据断言提示条数（超出只计数不展开）。</summary>
    internal const int MaxWarnings = 5;

    /// <summary>单条提示中句子片段的展示长度上限。</summary>
    internal const int MaxWarningSentenceChars = 120;

    private readonly ILogger _logger = loggerFactory.CreateLogger<AiClaimFilter>();

    public async Task<AiClaimFilterResult> FilterAsync(AiClaimFilterRequest request, CancellationToken ct = default)
    {
        var answer = request.Answer;
        if (string.IsNullOrWhiteSpace(answer) || request.Evidence.Count == 0)
        {
            return new AiClaimFilterResult(answer, 0, 0, false, "empty");
        }

        var rag = ragOptions.Value;
        if (!rag.ClaimFilterEnabled)
        {
            return new AiClaimFilterResult(answer, 0, 0, false, "disabled");
        }

        var knowledgeIds = request.Evidence.Select(item => item.KnowledgeId).Distinct().ToArray();
        var scope = claimFilterScopes.FirstOrDefault();
        if (scope is null || !await scope.IsEnabledAsync(knowledgeIds, ct).ConfigureAwait(false))
        {
            return new AiClaimFilterResult(answer, 0, 0, false, "scope_disabled");
        }

        var sentences = AiAnswerSentences.Split(answer);
        var eligible = sentences
            .Where(static sentence => sentence.Text.Length >= MinSentenceChars
                && !AiAnswerSentences.ContainsCode(sentence)
                && !sentence.Text.Contains("[ID:", StringComparison.Ordinal))
            .ToArray();
        if (eligible.Length == 0)
        {
            return new AiClaimFilterResult(answer, 0, 0, false, "no_eligible");
        }

        var model = await ResolveModelAsync(ct).ConfigureAwait(false);
        if (model is null)
        {
            return new AiClaimFilterResult(answer, eligible.Length, 0, false, "model_missing");
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            // 超时为「单轮」额度：首轮与重试各自计时，避免推理型模型首轮思考就耗尽共享预算。
            var perCallTimeout = TimeSpan.FromSeconds(Math.Clamp(rag.ClaimTimeoutSeconds, 1, 120));

            IReadOnlyList<AiAnswerSentence> eligibleSentences = eligible;
            var client = clientProvider.GetClient(model);
            var budget = Math.Clamp(eligible.Length * 24, 128, 2_000);
            // 推理型模型会把预算耗在思考上导致正文为空，由统一口径关闭推理并抬升预算重试一次。
            var invocation = await AiStructuredInvoker.InvokeAsync(client,
                new ChatMessage(ChatRole.User, BuildPrompt(eligibleSentences, request.Evidence)), budget,
                text => ParseProbabilities(text, eligible.Length) is not null,
                perCallTimeout: perCallTimeout, ct: ct)
                .ConfigureAwait(false);

            var probs = ParseProbabilities(invocation.Text, eligible.Length);
            if (probs is null)
            {
                await RecordAsync(request.UserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
                Log.LogParseFailed(_logger, model.ModelKey);
                return new AiClaimFilterResult(answer, eligible.Length, 0, false, "parse_failed");
            }

            // 成功路径必须带真实用量：结构化调用已累计首轮与重试的输入/输出 token，
            // 记 0 会让 ClaimReview 场景的成本归因失真。
            await RecordAsync(request.UserId, model, startedAt, invocation.InputTokens,
                invocation.OutputTokens, success: true).ConfigureAwait(false);
            var mode = AiRagOptions.NormalizeClaimFilterMode(rag.ClaimFilterMode);
            if (mode == AiRagOptions.ClaimFilterModeStrict)
            {
                return ApplyStrict(answer, eligible, probs, rag);
            }

            var warning = ApplyWarning(answer, eligible, probs, rag);
            if (warning.Reason == "warning")
            {
                Log.LogClaimsWarned(_logger, warning.WarningList.Count);
            }

            return warning;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            await RecordAsync(request.UserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.LogClaimFilterFailed(_logger, ex, model.ModelKey, "timeout");
            return new AiClaimFilterResult(answer, eligible.Length, 0, false, "timeout");
        }
        catch (Exception ex)
        {
            await RecordAsync(request.UserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.LogClaimFilterFailed(_logger, ex, model.ModelKey, "error");
            return new AiClaimFilterResult(answer, eligible.Length, 0, false, "error");
        }
    }

    /// <summary>全局默认文本聊天模型；无可用模型返回 null（由调用方降级为原答案）。</summary>
    private async Task<AiModelDescriptor?> ResolveModelAsync(CancellationToken ct)
    {
        var chatModels = (await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false))
            .Where(model => model.ModelType == AiModelTypes.Chat)
            .ToArray();
        if (chatModels.Length == 0)
        {
            Log.ModelMissing(_logger);
            return null;
        }

        return chatModels.FirstOrDefault(candidate => candidate.IsDefault) ?? chatModels[0];
    }

    /// <summary>判定提示词：证据块 + 待检句子，要求逐句返回支持概率 JSON。</summary>
    private static string BuildPrompt(IReadOnlyList<AiAnswerSentence> sentences, IReadOnlyList<AiChatCitation> evidence)
    {
        var prompt = new System.Text.StringBuilder();
        prompt.AppendLine("你是答案证据核验器。请阅读下列证据片段与待检句子，逐句判断该句内容能否被证据支持。");
        prompt.AppendLine("只输出 JSON，格式为 {\"items\":[{\"index\":0,\"prob\":0.91}]}：index 为句子编号（从 0 开始），prob 为 0 到 1 的支持概率；不要输出任何解释。");
        prompt.AppendLine();
        prompt.AppendLine("证据片段：");
        for (var i = 0; i < evidence.Count; i++)
        {
            var snippet = evidence[i].Snippet;
            if (snippet.Length > MaxEvidenceCharsPerSnippet)
            {
                snippet = snippet[..MaxEvidenceCharsPerSnippet];
            }

            prompt.Append("【证据 ").Append(i + 1).Append('】').AppendLine(snippet);
        }

        prompt.AppendLine();
        prompt.AppendLine("待检句子：");
        for (var i = 0; i < sentences.Count; i++)
        {
            prompt.Append("【句子 ").Append(i).Append('】').AppendLine(sentences[i].Text);
        }

        return prompt.ToString();
    }

    private static JsonElement? GetProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.Ordinal))
            {
                return property.Value;
            }
        }

        return null;
    }

    /// <summary>解析模型输出的逐句概率；必须覆盖全部待检句子且取值合法，否则视为解析失败。</summary>
    internal static double[]? ParseProbabilities(string? raw, int sentenceCount)
    {
        var json = AiJsonReplyExtractor.Extract(raw);
        if (json is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var items = GetProperty(root, "items");
            if (items is null || items.Value.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var probs = new double[sentenceCount];
            var seen = new bool[sentenceCount];
            foreach (var item in items.Value.EnumerateArray())
            {
                var indexElement = GetProperty(item, "index");
                var probElement = GetProperty(item, "prob");
                if (item.ValueKind != JsonValueKind.Object
                    || indexElement is null
                    || indexElement.Value.ValueKind != JsonValueKind.Number
                    || !indexElement.Value.TryGetInt32(out var index)
                    || index < 0
                    || index >= sentenceCount
                    || probElement is null)
                {
                    return null;
                }

                var probNode = probElement.Value;
                var prob = probNode.ValueKind switch
                {
                    JsonValueKind.Number => probNode.GetDouble(),
                    JsonValueKind.String when double.TryParse(probNode.GetString(),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
                    _ => double.NaN
                };
                if (double.IsNaN(prob) || prob is < 0 or > 1)
                {
                    return null;
                }

                probs[index] = prob;
                seen[index] = true;
            }

            return seen.All(static marked => marked) ? probs : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>阈值回落 + 护栏：删除比例超限时按系数放宽；到下限仍超限则整答案回退。</summary>
    internal static (string Answer, int Removed, bool Degraded, double Threshold) ApplyThreshold(
        string answer, IReadOnlyList<AiAnswerSentence> sentences, IReadOnlyList<double> probs, AiRagOptions rag)
    {
        var threshold = Math.Clamp(rag.ClaimThreshold, 0d, 1d);
        var floor = Math.Clamp(rag.ClaimThresholdFloor, 0d, threshold);
        var maxRemoval = Math.Clamp(rag.ClaimMaxRemovalRatio, 0d, 1d);
        var factor = rag.ClaimThresholdRelaxFactor;

        while (true)
        {
            var removed = CountRemoved(probs, threshold);
            var ratio = sentences.Count == 0 ? 0d : (double)removed / sentences.Count;
            if (ratio <= maxRemoval || threshold <= floor || factor <= 0 || factor >= 1)
            {
                var filtered = BuildFilteredAnswer(answer, sentences, probs, threshold);
                return (filtered, removed, ratio > maxRemoval, threshold);
            }

            threshold = Math.Max(floor, threshold * factor);
        }
    }

    /// <summary>Strict 档：低相关句改写为「根据资料无法确认」；删除比例超护栏整答案回退。</summary>
    private AiClaimFilterResult ApplyStrict(string answer, AiAnswerSentence[] sentences,
        IReadOnlyList<double> probs, AiRagOptions rag)
    {
        var (filtered, removed, degraded, threshold) = ApplyThreshold(answer, sentences, probs, rag);
        if (degraded)
        {
            Log.LogClaimFilterDegraded(_logger, removed, sentences.Length, threshold);
            return new AiClaimFilterResult(UncertainText, sentences.Length, removed, true, "removal_guard");
        }

        if (removed > 0)
        {
            Log.LogClaimsFiltered(_logger, removed, sentences.Length, threshold);
        }

        return new AiClaimFilterResult(filtered, sentences.Length, removed, false,
            removed > 0 ? "filtered" : null);
    }

    /// <summary>
    /// Warning 档（默认）：不篡改原文语义，仅产出无证据断言提示；
    /// 超出处置上限只收敛条数，提示语保持可定位（含句子片段）。
    /// </summary>
    internal static AiClaimFilterResult ApplyWarning(string answer, IReadOnlyList<AiAnswerSentence> sentences,
        IReadOnlyList<double> probs, AiRagOptions rag)
    {
        var threshold = Math.Clamp(rag.ClaimThreshold, 0d, 1d);
        var warnings = new List<string>();
        var truncated = 0;
        for (var i = 0; i < sentences.Count; i++)
        {
            if (probs[i] >= threshold)
            {
                continue;
            }

            if (warnings.Count >= MaxWarnings)
            {
                truncated++;
                continue;
            }

            var text = sentences[i].Text.Trim();
            if (text.Length == 0)
            {
                continue;
            }

            warnings.Add(text.Length <= MaxWarningSentenceChars ? text : string.Concat(text[..MaxWarningSentenceChars], "…"));
        }

        if (truncated > 0)
        {
            warnings.Add($"另有 {truncated} 处未展开");
        }

        return new AiClaimFilterResult(answer, sentences.Count, 0, false,
            warnings.Count > 0 ? "warning" : null, warnings);
    }

    private static int CountRemoved(IReadOnlyList<double> probs, double threshold)
    {
        var count = 0;
        foreach (var prob in probs)
        {
            if (prob < threshold)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>把低于阈值的句子整句替换为「根据资料无法确认」（保留句后空白）。</summary>
    private static string BuildFilteredAnswer(string answer, IReadOnlyList<AiAnswerSentence> sentences,
        IReadOnlyList<double> probs, double threshold)
    {
        var builder = new System.Text.StringBuilder(answer.Length);
        var cursor = 0;
        for (var i = 0; i < sentences.Count; i++)
        {
            var span = sentences[i];
            builder.Append(answer, cursor, span.Start - cursor);
            builder.Append(probs[i] < threshold ? UncertainText : span.Text);
            cursor = span.ContentEnd;
        }

        builder.Append(answer, cursor, answer.Length - cursor);
        return builder.ToString();
    }

    /// <summary>按 ClaimReview 场景记一行；写失败只告警，不影响问答主流程。</summary>
    private Task RecordAsync(long userId, AiModelDescriptor model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.ClaimReview,
                startedAt, input, output, success, CancellationToken.None);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Claim Filter 完成（改写 {Removed}/{Total} 句，阈值 {Threshold}）")]
        public static partial void LogClaimsFiltered(ILogger logger, int removed, int total, double threshold);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Claim Filter Warning 档产出 {Count} 条无证据断言提示（未改写原文）")]
        public static partial void LogClaimsWarned(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim Filter 删除比例超过护栏（{Removed}/{Total} 句，阈值 {Threshold}），整答案已回退为「根据资料无法确认」")]
        public static partial void LogClaimFilterDegraded(ILogger logger, int removed, int total, double threshold);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Claim Filter 输出无法解析（模型 {ModelKey}），已降级为原答案")]
        public static partial void LogParseFailed(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Claim Filter 失败（模型 {ModelKey}，原因 {Reason}），已降级为原答案")]
        public static partial void LogClaimFilterFailed(ILogger logger, Exception exception, string modelKey, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "没有可用的聊天模型，Claim Filter 已跳过")]
        public static partial void ModelMissing(ILogger logger);
    }
}
