using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Serialization;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 图谱实体语义合并裁决适配器：判断候选实体对是否指向同一现实实体并给出保留规范名。
/// 失败/无模型/解析失败返回 <c>Succeeded=false</c>，由模块侧降级保留异名实体。
/// </summary>
public sealed partial class KnowledgeGraphMergeJudge(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    ILoggerFactory loggerFactory,
    IEnumerable<IAiKnowledgeCompileCache> compileCaches,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeGraphMergeJudge
{
    private const int MaxOutputTokens = 4_000;

    private readonly ILogger _logger = loggerFactory.CreateLogger<KnowledgeGraphMergeJudge>();
    private readonly CompileLlmCacheHelper _cache =
        new(compileCaches, ragOptions, timeProvider, loggerFactory.CreateLogger<KnowledgeGraphMergeJudge>());

    public async Task<AiKnowledgeGraphMergeJudgeResult> JudgeAsync(
        IReadOnlyList<AiKnowledgeGraphMergePairInput> pairs, long userId = 0, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        if (pairs.Count == 0)
        {
            return new AiKnowledgeGraphMergeJudgeResult([], true);
        }

        var model = await ResolveModelAsync(ct).ConfigureAwait(false);
        if (model is null)
        {
            Log.ModelMissing(_logger);
            return new AiKnowledgeGraphMergeJudgeResult([], false, "无可用聊天模型");
        }

        var promptText = BuildPrompt(pairs);
        var cached = await _cache.TryGetAsync<List<AiKnowledgeGraphMergeJudgment>>(
            CompileLlmCacheHelper.KindGraphMerge, model.ModelKey,
            AiKnowledgeCompilePromptVersions.GraphMergeV1, promptText, ct).ConfigureAwait(false);
        if (cached is not null)
        {
            return new AiKnowledgeGraphMergeJudgeResult(cached, true);
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var client = clientProvider.GetClient(model);
            var prompt = new ChatMessage(ChatRole.User, promptText);
            var invocation = await AiStructuredInvoker.InvokeAsync(client, prompt, MaxOutputTokens,
                    text => ParseJudgments(text, pairs.Count) is not null,
                    retryMaxOutputTokens: 8_000,
                    perCallTimeout: TimeSpan.FromSeconds(60), ct: ct)
                .ConfigureAwait(false);

            await RecordAsync(userId, model, startedAt, invocation.InputTokens,
                invocation.OutputTokens, success: true).ConfigureAwait(false);
            var judgments = ParseJudgments(invocation.Text, pairs.Count);
            if (judgments is null)
            {
                Log.ParseFailed(_logger, model.ModelKey);
                return new AiKnowledgeGraphMergeJudgeResult([], false, "图谱合并裁决结果无法解析");
            }

            await _cache.SetAsync(CompileLlmCacheHelper.KindGraphMerge, model.ModelKey,
                AiKnowledgeCompilePromptVersions.GraphMergeV1, promptText, judgments,
                invocation.InputTokens, invocation.OutputTokens, ct).ConfigureAwait(false);
            return new AiKnowledgeGraphMergeJudgeResult(judgments, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var isTimeout = ex is OperationCanceledException;
            await RecordAsync(userId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.JudgeFailed(_logger, ex, model.ModelKey, isTimeout ? "timeout" : "error");
            return new AiKnowledgeGraphMergeJudgeResult([], false,
                isTimeout ? "图谱合并裁决调用超时" : "图谱合并裁决调用失败");
        }
    }

    private Task RecordAsync(long userId, AiModelDescriptor model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(userId,
                model.ModelKey, model.ModelName, AiUsageScenes.Graph,
                startedAt, input, output, success, CancellationToken.None);

    private static string BuildPrompt(IReadOnlyList<AiKnowledgeGraphMergePairInput> pairs)
    {
        var lines = string.Join('\n', pairs.Select((pair, index) =>
            $"[index={index.ToString(CultureInfo.InvariantCulture)}] "
            + $"A=\"{pair.SourceName}\" (type={pair.SourceType}) | B=\"{pair.TargetName}\" (type={pair.TargetType})"));
        return $$"""
你是知识图谱实体消歧裁决员。请判断每一对实体名称是否指向同一个现实实体/概念（考虑简称、全称、中英文别名、错别字与常见写法差异；仅字面相近但含义不同不算重复）。
规则：
1. 对每个输入下标 index 给出一条结论：duplicated 表示两者是否重复；merged 在 duplicated=true 时给出两者中更适合作为规范保留名的名称（优先取自该对 A 或 B 的原名），duplicated=false 时可为空字符串。
2. 必须覆盖全部输入下标，index 原样返回。
3. 只输出 JSON 对象：{"pairs":[{"index":0,"duplicated":true,"merged":"保留名"}]}

候选对：
{{lines}}
""";
    }

    internal static List<AiKnowledgeGraphMergeJudgment>? ParseJudgments(string? raw, int pairCount)
    {
        var json = AiJsonReplyExtractor.Extract(raw);
        if (json is null || pairCount <= 0)
        {
            return json is null ? null : [];
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("pairs", out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var judgments = new List<AiKnowledgeGraphMergeJudgment>();
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("index", out var indexElement)
                    || indexElement.ValueKind != JsonValueKind.Number
                    || !indexElement.TryGetInt32(out var index)
                    || index < 0 || index >= pairCount)
                {
                    continue;
                }
                var duplicated = item.TryGetProperty("duplicated", out var dupElement)
                    && (dupElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    && dupElement.ValueKind == JsonValueKind.True;
                string? merged = item.TryGetProperty("merged", out var mergedElement)
                    && mergedElement.ValueKind == JsonValueKind.String
                    ? mergedElement.GetString()?.Trim()
                    : null;
                judgments.Add(new AiKnowledgeGraphMergeJudgment(index, duplicated,
                    string.IsNullOrWhiteSpace(merged) ? null : merged));
            }

            return judgments;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<AiModelDescriptor?> ResolveModelAsync(CancellationToken ct)
    {
        var chatModels = (await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false))
            .Where(model => model.ModelType == AiModelTypes.Chat)
            .ToArray();
        if (chatModels.Length == 0)
        {
            return null;
        }
        return chatModels.FirstOrDefault(model => model.IsDefault) ?? chatModels[0];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "没有可用的聊天模型，图谱合并裁决已跳过")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "图谱合并裁决输出无法解析（模型 {ModelKey}），本批降级保留双实体")]
        public static partial void ParseFailed(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "图谱合并裁决失败（模型 {ModelKey}，原因 {Reason}），本批降级保留双实体")]
        public static partial void JudgeFailed(ILogger logger, Exception exception, string modelKey, string reason);
    }
}
