using System.Diagnostics;
using System.Text.RegularExpressions;

using Microsoft.Extensions.AI;

using MudAdmin.AI.Usage;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 索引期分块关键词/问题增强（<c>keyword_prompt.md</c> / <c>question_prompt.md</c> 对译）。
/// <para>
/// 走既有 OpenAI 兼容客户端与默认 Chat 模型；块数、并发、总时长、单块超时四道预算硬约束。
/// 任一调用失败/超时/配额不足只让对应块字段留空并返回文档级注记，<b>绝不抛出</b>——
/// 索引主链路不应因增强失败而失败。
/// </para>
/// </summary>
public sealed partial class ChunkEnhancer(
    ISysAiModelRepository modelRepository,
    IAiChatClientProvider clientProvider,
    IOptions<AiOptions> options,
    ILogger<ChunkEnhancer> logger,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeChunkEnhancer
{
    private const int MaxKeywordChars = 64;
    private const int MaxQuestionChars = 200;

    /// <summary>单块摘要字符上限；与 <c>AiKnowledgeChunk.MaxSummaryLength</c>（512）对齐，超长截断。</summary>
    private const int MaxSummaryChars = 512;

    private static readonly Regex KeywordSeparators = GetKeywordSeparators();
    private static readonly Regex QuestionNumberPrefix = GetQuestionNumberPrefix();

    public async Task<AiKnowledgeChunkEnhanceResult> EnhanceAsync(AiKnowledgeChunkEnhanceRequest request,
        CancellationToken ct = default)
    {
        var contents = request.Contents;
        var items = new AiKnowledgeChunkEnhancement[contents.Count];
        Array.Fill(items, new AiKnowledgeChunkEnhancement(null, null));
        var rag = options.Value.Rag;
        var autoQuestions = request.AutoQuestions ?? rag.AutoQuestions;
        var autoSummary = request.AutoSummary ?? rag.AutoSummary;
        if (contents.Count == 0 || request.MaxBlocks <= 0
            || (!rag.AutoKeywords && !autoQuestions && !autoSummary))
        {
            return new AiKnowledgeChunkEnhanceResult(items);
        }

        var model = await modelRepository.GetDefaultAsync(AiModelTypes.Chat, ct);
        if (model is null)
        {
            Log.LogModelMissing(logger);
            return new AiKnowledgeChunkEnhanceResult(items, "未配置默认对话模型，已跳过分块关键词/问题增强");
        }

        var client = clientProvider.GetClient(AiModelRegistry.ToDescriptor(model));
        var budget = Math.Clamp(request.MaxBlocks, 0, contents.Count);
        var maxChars = Math.Clamp(rag.EnhanceMaxCharsPerChunk, 200, 100_000);
        var failed = 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(rag.EnhanceTimeoutSeconds, 1, 600)));
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, budget), new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(rag.EnhanceConcurrency, 1, 16),
                // 总时长预算必须作用在调度上：预算耗尽后不再派发剩余块，而不是让它们排完队再逐个超时。
                CancellationToken = timeout.Token
            }, async (index, _) =>
            {
                try
                {
                    using var chunkTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                    chunkTimeout.CancelAfter(TimeSpan.FromSeconds(
                        Math.Clamp(rag.EnhancePerChunkTimeoutSeconds, 1, 120)));

                    string? keywordText = null;
                    string? questionText = null;
                    string? summaryText = null;
                    if (autoSummary)
                    {
                        summaryText = await CompleteAsync(client, model, request.OwnerUserId,
                            BuildSummaryPrompt(contents[index], maxChars), chunkTimeout.Token, ct);
                    }
                    if (rag.AutoKeywords)
                    {
                        keywordText = await CompleteAsync(client, model, request.OwnerUserId,
                            BuildKeywordPrompt(contents[index], rag.AutoKeywordsTopN, maxChars), chunkTimeout.Token, ct);
                    }
                    if (autoQuestions)
                    {
                        questionText = await CompleteAsync(client, model, request.OwnerUserId,
                            BuildQuestionPrompt(contents[index], rag.AutoQuestionsTopN, maxChars), chunkTimeout.Token, ct);
                    }
                    items[index] = new AiKnowledgeChunkEnhancement(
                        ParseKeywords(keywordText, rag.AutoKeywordsTopN),
                        ParseQuestions(questionText, rag.AutoQuestionsTopN),
                        ParseSummary(summaryText));
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    Interlocked.Increment(ref failed);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Interlocked.Increment(ref failed);
                    Log.LogChunkFailed(logger, index, ex);
                }
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // 总时长预算耗尽：已完成的块结果保留，未派发的块字段留空。
        }

        var notes = new List<string>(3);
        if (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            notes.Add($"增强总时长超出预算（{rag.EnhanceTimeoutSeconds} 秒），剩余块已留空");
        }
        if (failed > 0)
        {
            notes.Add($"部分分块增强失败（{failed}/{budget}），失败块的关键词/问题/摘要已留空");
        }
        if (budget < contents.Count)
        {
            notes.Add($"单文档增强块数上限 {budget}，其余 {contents.Count - budget} 块已留空");
        }
        return new AiKnowledgeChunkEnhanceResult(items, notes.Count == 0 ? null : string.Join("；", notes));
    }

    /// <summary>
    /// 单次增强调用（不占对话配额）；异常向上抛由块级兜底。
    /// 除调用方主动取消外都按索引场景记一行用量（成功/零产出/异常），写失败只告警。
    /// </summary>
    private async Task<string?> CompleteAsync(IChatClient client, SysAiModel model, long ownerUserId,
        string prompt, CancellationToken chunkCt, CancellationToken callerCt)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var response = await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, prompt)],
                new ChatOptions { Temperature = 0.2f, MaxOutputTokens = 256 }, chunkCt);
            var (input, output) = AiResponseUsage.Read(response);
            var text = response.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                await RecordAsync(ownerUserId, model, startedAt, input, output, success: false);
                return null;
            }

            await RecordAsync(ownerUserId, model, startedAt, input, output, success: true);
            return text;
        }
        catch
        {
            // 只有调用方（用户/索引任务）主动取消才不落失败行；单块超时/总预算耗尽按失败记账
            if (!callerCt.IsCancellationRequested)
            {
                await RecordAsync(ownerUserId, model, startedAt, 0, 0, success: false);
            }
            throw;
        }
    }

    private Task RecordAsync(long ownerUserId, SysAiModel model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(ownerUserId, model.ModelKey, model.ModelName, AiUsageScenes.Index,
                startedAt, input, output, success, CancellationToken.None);

    private static string BuildKeywordPrompt(string content, int topN, int maxChars)
    {
        var text = Clip(content, maxChars);
        return $"""
## Role
You are a text analyzer.

## Task
Extract the most important keywords/phrases of a given piece of text content.

## Requirements
- Summarize the text content, and give the top {Math.Clamp(topN, 1, 20)} important keywords/phrases.
- The keywords MUST be in the same language as the given piece of text content.
- The keywords are delimited by ENGLISH COMMA.
- Output keywords ONLY.

---

## Text Content
{text}
""";
    }

    private static string BuildQuestionPrompt(string content, int topN, int maxChars)
    {
        var text = Clip(content, maxChars);
        return $"""
## Role
You are a text analyzer.

## Task
Propose {Math.Clamp(topN, 1, 20)} questions about a given piece of text content.

## Requirements
- Understand and summarize the text content, and propose the top {Math.Clamp(topN, 1, 20)} important questions.
- The questions SHOULD NOT have overlapping meanings.
- The questions SHOULD cover the main content of the text as much as possible.
- The questions MUST be in the same language as the given piece of text content.
- One question per line.
- Output questions ONLY.

---

## Text Content
{text}
""";
    }

    private static string BuildSummaryPrompt(string content, int maxChars)
    {
        var text = Clip(content, maxChars);
        return $"""
## Role
You are a text analyzer.

## Task
Summarize a given piece of text content into ONE concise sentence.

## Requirements
- Capture the main idea of the text; keep it faithful without adding facts.
- The summary MUST be in the same language as the given piece of text content.
- Output the summary ONLY, without any prefix or explanation.

---

## Text Content
{text}
""";
    }

    private static string Clip(string content, int maxChars)
        => content.Length <= maxChars ? content : content[..maxChars];

    private static string? ParseKeywords(string? raw, int topN)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in KeywordSeparators.Split(raw))
        {
            var value = Normalize(candidate);
            if (value.Length == 0 || value.Length > MaxKeywordChars || !seen.Add(value))
            {
                continue;
            }
            result.Add(value);
            if (result.Count >= Math.Clamp(topN, 1, 20))
            {
                break;
            }
        }
        return result.Count == 0 ? null : string.Join(',', result);
    }

    private static string? ParseQuestions(string? raw, int topN)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var value = Normalize(line);
            if (value.Length < 2 || value.Length > MaxQuestionChars || !seen.Add(value))
            {
                continue;
            }
            result.Add(value);
            if (result.Count >= Math.Clamp(topN, 1, 20))
            {
                break;
            }
        }
        return result.Count == 0 ? null : string.Join('\n', result);
    }

    private static string? ParseSummary(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        // 模型偶发多行输出时只取首行，避免把整段塞进 512 列宽。
        var firstLine = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];
        var value = Normalize(firstLine);
        return value.Length == 0 ? null : (value.Length <= MaxSummaryChars ? value : value[..MaxSummaryChars]);
    }

    private static string Normalize(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return string.Empty;
        }
        var value = candidate.Trim().Trim('"', '\'', '`', '“', '”', '‘', '’', '-', '*', ' ');
        value = QuestionNumberPrefix.Replace(value, string.Empty);
        return value.Trim();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "未配置默认对话模型，已跳过分块关键词/问题增强")]
        public static partial void LogModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "分块增强失败：index={Index}")]
        public static partial void LogChunkFailed(ILogger logger, int index, Exception exception);
    }

    [GeneratedRegex(@"[,，;；、\r\n]+", RegexOptions.Compiled)]
    private static partial Regex GetKeywordSeparators();
    [GeneratedRegex(@"^\d+[\.、:：\)]\s*", RegexOptions.Compiled)]
    private static partial Regex GetQuestionNumberPrefix();
}
