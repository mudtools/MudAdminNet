using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Serialization;
using MudAdmin.AI.Usage;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 编译期图谱实体/关系抽取：从文档分段中提取实体、别名、类型、描述与有向关系，并绑定证据分段。
/// <para>
/// 失败、无默认模型或解析不出结果时返回空集与降级注记，<b>绝不抛出</b>（取消除外），
/// 由编译编排按 <c>graph_skipped</c> 计入产物统计。名称/关系的最终归一化去重在知识模块完成。
/// </para>
/// </summary>
public sealed partial class KnowledgeGraphEntityRelationExtractor(
    ISysAiModelRepository modelRepository,
    IAiChatClientProvider clientProvider,
    ILogger<KnowledgeGraphEntityRelationExtractor> logger,
    IEnumerable<IAiKnowledgeCompileCache> compileCaches,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeEntityRelationExtractor
{
    private const int MaxPromptContentChars = 16_000;

    /// <summary>首轮输出预算；推理型模型可能把预算全部耗在思考上，触发一次重试。</summary>
    private const int FirstAttemptMaxOutputTokens = 2_500;

    /// <summary>重试预算上限：实体关系 JSON 体量大，8000 会截断成不完整 JSON 而降级。</summary>
    private const int RetryMaxOutputTokens = 16_000;

    private readonly CompileLlmCacheHelper _cache = new(compileCaches, ragOptions, timeProvider, logger);

    public async Task<AiKnowledgeEntityRelationResult> ExtractAsync(AiKnowledgeEntityRelationRequest request,
        CancellationToken ct = default)
    {
        if (request.Chunks.Count == 0)
        {
            return new AiKnowledgeEntityRelationResult([], [], "文档无可见正文，已跳过图谱抽取");
        }

        var model = await modelRepository.GetDefaultAsync(AiModelTypes.Chat, ct);
        if (model is null)
        {
            Log.LogModelMissing(logger, "图谱实体关系");
            return new AiKnowledgeEntityRelationResult([], [], "未配置默认对话模型，已跳过图谱抽取");
        }

        var promptText = BuildPrompt(request);
        var cached = await _cache.TryGetAsync<AiKnowledgeEntityRelationResult>(
            CompileLlmCacheHelper.KindGraphExtract, model.ModelKey,
            AiKnowledgeCompilePromptVersions.GraphExtractV1, promptText, ct).ConfigureAwait(false);
        if (cached is { Note: null } && (cached.Entities.Count > 0 || cached.Relations.Count > 0))
        {
            return cached with { Note = null };
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var client = clientProvider.GetClient(AiModelRegistry.ToDescriptor(model));
            var prompt = new ChatMessage(ChatRole.User, promptText);
            // 推理型模型会把首轮预算全部耗在思考上导致正文为空/截断，由统一口径关闭推理并抬升预算重试。
            var invocation = await AiStructuredInvoker.InvokeAsync(client, prompt, FirstAttemptMaxOutputTokens,
                    text => !string.IsNullOrWhiteSpace(AiJsonReplyExtractor.Extract(text)),
                    retryMaxOutputTokens: RetryMaxOutputTokens, ct: ct)
                .ConfigureAwait(false);

            await RecordAsync(request.OwnerUserId, model, startedAt, invocation.InputTokens,
                invocation.OutputTokens, success: true).ConfigureAwait(false);
            if (invocation.Attempts > 1)
            {
                Log.RetryForUnusableOutput(logger);
            }

            var parsed = Parse(invocation.Text, request);
            if (parsed.Note is null)
            {
                await _cache.SetAsync(CompileLlmCacheHelper.KindGraphExtract, model.ModelKey,
                    AiKnowledgeCompilePromptVersions.GraphExtractV1, promptText, parsed,
                    invocation.InputTokens, invocation.OutputTokens, ct).ConfigureAwait(false);
            }
            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await RecordAsync(request.OwnerUserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.LogExtractionFailed(logger, ex, "图谱实体关系");
            return new AiKnowledgeEntityRelationResult([], [], "图谱实体关系抽取失败，已跳过（编译继续）");
        }
    }

    private Task RecordAsync(long ownerUserId, SysAiModel model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(ownerUserId, model.ModelKey, model.ModelName, AiUsageScenes.Graph,
                startedAt, input, output, success, CancellationToken.None);

    private static string BuildPrompt(AiKnowledgeEntityRelationRequest request)
    {
        var chunks = string.Join('\n', request.Chunks.Select(chunk =>
            $"- [chunk {chunk.ChunkId}] {(string.IsNullOrWhiteSpace(chunk.Heading) ? "" : $"({chunk.Heading}) ")}{chunk.Content}"));
        var text = chunks.Length <= MaxPromptContentChars ? chunks : chunks[..MaxPromptContentChars];
        return $$"""
## Role: Knowledge graph extraction expert.
## Rules:
 - Strict Evidence: Extract ONLY entities and relations explicitly mentioned in the chunks. Never invent, infer or complete missing information.
 - Entities: give a short canonical name, a coarse type (person/org/location/product/date/number/event/other), optional aliases, a one-sentence description, and the chunk ids that support it.
 - Relations: directed triple (source entity, relation type in lower snake case, target entity), a weight in [0,1] for confidence, and supporting chunk ids. Skip self-loops and duplicate pairs.
 - Chunk ids: use ONLY the numeric ids printed in the chunk list headers. Do not invent ids.
 - Budget: at most {{request.MaxEntities}} entities and {{request.MaxRelations}} relations. Prefer high-confidence items.
 - Empty Result: if nothing qualifies, output {"entities":[],"relations":[]}.
 - Output: ONLY a valid JSON object with keys "entities" and "relations". No Markdown, no notes.

## Document title: {{request.Title}}

---

## Chunks
{{text}}
""";
    }

    private static AiKnowledgeEntityRelationResult Parse(string? response, AiKnowledgeEntityRelationRequest request)
    {
        var json = AiJsonReplyExtractor.Extract(response);
        if (json is null)
        {
            return new AiKnowledgeEntityRelationResult([], [], "图谱抽取结果无法解析为 JSON，已跳过");
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new AiKnowledgeEntityRelationResult([], [], "图谱抽取结果不是 JSON 对象，已跳过");
            }

            var allowedChunks = request.Chunks.Select(chunk => chunk.ChunkId).ToHashSet();
            var entities = new List<AiKnowledgeExtractedEntity>();
            if (document.RootElement.TryGetProperty("entities", out var entitiesElement)
                && entitiesElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in entitiesElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var name = Text(item, "name");
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }
                    entities.Add(new AiKnowledgeExtractedEntity(name!,
                        string.IsNullOrWhiteSpace(Text(item, "type")) ? "other" : Text(item, "type")!,
                        StringList(item, "aliases"),
                        Text(item, "description"),
                        Evidence(item, allowedChunks)));
                }
            }

            var relations = new List<AiKnowledgeExtractedRelation>();
            if (document.RootElement.TryGetProperty("relations", out var relationsElement)
                && relationsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in relationsElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var source = Text(item, "source");
                    var target = Text(item, "target");
                    if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target)
                        || string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    relations.Add(new AiKnowledgeExtractedRelation(source!, string.IsNullOrWhiteSpace(Text(item, "source_type")) ? "other" : Text(item, "source_type")!,
                        target!, string.IsNullOrWhiteSpace(Text(item, "target_type")) ? "other" : Text(item, "target_type")!,
                        string.IsNullOrWhiteSpace(Text(item, "relation_type")) ? "related_to" : Text(item, "relation_type")!,
                        Weight(item),
                        Evidence(item, allowedChunks)));
                }
            }

            if (entities.Count == 0 && relations.Count == 0)
            {
                return new AiKnowledgeEntityRelationResult([], [], "模型未产出可用的实体或关系，已跳过");
            }
            return new AiKnowledgeEntityRelationResult(entities, relations, null);
        }
        catch (JsonException)
        {
            return new AiKnowledgeEntityRelationResult([], [], "图谱抽取结果 JSON 非法，已跳过");
        }
    }

    private static IReadOnlyList<long> Evidence(JsonElement element, HashSet<long> allowedChunks)
    {
        var ids = new HashSet<long>();
        if (element.TryGetProperty("evidence_chunk_ids", out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var id) && allowedChunks.Contains(id))
                {
                    ids.Add(id);
                }
            }
        }
        return [.. ids.Order()];
    }

    private static double Weight(JsonElement element)
        => element.TryGetProperty("weight", out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetDouble(out var weight)
            ? Math.Clamp(weight, 0d, 1d)
            : 0.5d;

    private static string[] StringList(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var items = value.EnumerateArray()
            .Select(Scalar)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return items.Length == 0 ? [] : items;
    }

    private static string? Text(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) ? Scalar(value) : null;

    private static string? Scalar(JsonElement element)
    {
        var value = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "未配置默认对话模型，已跳过{Stage}抽取")]
        public static partial void LogModelMissing(ILogger logger, string stage);

        [LoggerMessage(Level = LogLevel.Information, Message = "图谱抽取输出不可用，已重试一次")]
        public static partial void RetryForUnusableOutput(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Stage}抽取失败")]
        public static partial void LogExtractionFailed(ILogger logger, Exception exception, string stage);
    }
}
