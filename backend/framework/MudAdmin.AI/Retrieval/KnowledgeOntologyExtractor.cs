using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.AI.Serialization;
using MudAdmin.AI.Usage;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 编译期本体断言抽取：从文档分段中产出（主语-谓语-宾语）三元组并绑定证据分段。
/// <para>
/// 失败、无默认模型或解析不出结果时返回空集与降级注记，<b>绝不抛出</b>（取消除外）；
/// 谓词归一化在知识模块完成，本适配器只保证证据分段来自输入集合。
/// </para>
/// </summary>
public sealed partial class KnowledgeOntologyExtractor(
    ISysAiModelRepository modelRepository,
    IAiChatClientProvider clientProvider,
    ILogger<KnowledgeOntologyExtractor> logger,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeOntologyExtractor
{
    private const int MaxPromptContentChars = 16_000;

    /// <summary>首轮输出预算；推理型模型可能把预算全部耗在思考上，触发一次重试。</summary>
    private const int FirstAttemptMaxOutputTokens = 2_000;

    /// <summary>重试预算上限：断言集合 JSON 体量大，8000 会截断成不完整 JSON 而降级。</summary>
    private const int RetryMaxOutputTokens = 16_000;

    public async Task<AiKnowledgeOntologyResult> ExtractAsync(AiKnowledgeOntologyRequest request,
        CancellationToken ct = default)
    {
        if (request.Chunks.Count == 0)
        {
            return new AiKnowledgeOntologyResult([], "文档无可见正文，已跳过本体抽取");
        }

        var model = await modelRepository.GetDefaultAsync(AiModelTypes.Chat, ct);
        if (model is null)
        {
            Log.LogModelMissing(logger, "本体断言");
            return new AiKnowledgeOntologyResult([], "未配置默认对话模型，已跳过本体抽取");
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var client = clientProvider.GetClient(AiModelRegistry.ToDescriptor(model));
            var prompt = new ChatMessage(ChatRole.User, BuildPrompt(request));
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

            return Parse(invocation.Text, request);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await RecordAsync(request.OwnerUserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.LogExtractionFailed(logger, ex, "本体断言");
            return new AiKnowledgeOntologyResult([], "本体断言抽取失败，已跳过（编译继续）");
        }
    }

    private Task RecordAsync(long ownerUserId, SysAiModel model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(ownerUserId, model.ModelKey, model.ModelName, AiUsageScenes.Graph,
                startedAt, input, output, success, CancellationToken.None);

    private static string BuildPrompt(AiKnowledgeOntologyRequest request)
    {
        var chunks = string.Join('\n', request.Chunks.Select(chunk =>
            $"- [chunk {chunk.ChunkId}] {(string.IsNullOrWhiteSpace(chunk.Heading) ? "" : $"({chunk.Heading}) ")}{chunk.Content}"));
        var text = chunks.Length <= MaxPromptContentChars ? chunks : chunks[..MaxPromptContentChars];
        return $$"""
## Role: Ontology assertion extraction expert.
## Rules:
 - Strict Evidence: Extract ONLY assertions explicitly supported by the chunks. Never invent or infer facts.
 - Shape: each item has subject (short canonical name), predicate (lower snake case verb/relation such as works_for / located_in / part_of), object (short value or entity name), and evidence chunk ids.
 - Chunk ids: use ONLY the numeric ids printed in the chunk list headers. Do not invent ids.
 - Quality: prefer unambiguous, deduplicated triples; skip trivial or purely linguistic statements.
 - Empty Result: if nothing qualifies, output {"assertions":[]}.
 - Output: ONLY a valid JSON object with key "assertions". No Markdown, no notes.

## Document title: {{request.Title}}

---

## Chunks
{{text}}
""";
    }

    private static AiKnowledgeOntologyResult Parse(string? response, AiKnowledgeOntologyRequest request)
    {
        var json = AiJsonReplyExtractor.Extract(response);
        if (json is null)
        {
            return new AiKnowledgeOntologyResult([], "本体抽取结果无法解析为 JSON，已跳过");
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new AiKnowledgeOntologyResult([], "本体抽取结果不是 JSON 对象，已跳过");
            }

            var allowedChunks = request.Chunks.Select(chunk => chunk.ChunkId).ToHashSet();
            var assertions = new List<AiKnowledgeExtractedAssertion>();
            if (!document.RootElement.TryGetProperty("assertions", out var assertionsElement)
                || assertionsElement.ValueKind != JsonValueKind.Array)
            {
                return new AiKnowledgeOntologyResult([], "本体抽取结果缺少 assertions 数组，已跳过");
            }
            foreach (var item in assertionsElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                var subject = Text(item, "subject");
                var predicate = Text(item, "predicate");
                var value = Text(item, "object") ?? Text(item, "object_value");
                if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(predicate)
                    || string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }
                assertions.Add(new AiKnowledgeExtractedAssertion(subject!, predicate!, value!, Evidence(item, allowedChunks)));
            }

            if (assertions.Count == 0)
            {
                return new AiKnowledgeOntologyResult([], "模型未产出可用的本体断言，已跳过");
            }
            return new AiKnowledgeOntologyResult(assertions, null);
        }
        catch (JsonException)
        {
            return new AiKnowledgeOntologyResult([], "本体抽取结果 JSON 非法，已跳过");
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

    private static string? Text(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "未配置默认对话模型，已跳过{Stage}抽取")]
        public static partial void LogModelMissing(ILogger logger, string stage);

        [LoggerMessage(Level = LogLevel.Information, Message = "本体抽取输出不可用，已重试一次")]
        public static partial void RetryForUnusableOutput(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Stage}抽取失败")]
        public static partial void LogExtractionFailed(ILogger logger, Exception exception, string stage);
    }
}
