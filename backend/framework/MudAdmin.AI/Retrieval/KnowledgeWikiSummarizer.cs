using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Serialization;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 知识编译期 Wiki 摘要适配器：结构树节点摘要与关键词的唯一模型产出入口。
/// <para>
/// <b>失败语义</b>：未配置模型 / 调用超时 / 输出不可解析一律返回空字段 + 注记，不抛业务异常，编译继续。
/// </para>
/// <para>
/// <b>用量归因</b>：按 <see cref="AiUsageScenes.Compile"/> 落一行用量，写失败只告警，不占对话配额；
/// 只回传模型生成的摘要与关键词，不回传原文，避免摘要端口变成原文外泄通道。
/// </para>
/// </summary>
public sealed partial class KnowledgeWikiSummarizer(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    ILoggerFactory loggerFactory,
    IEnumerable<IAiKnowledgeCompileCache> compileCaches,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeWikiSummarizer
{
    /// <summary>进入摘要 prompt 的单条正文字符预算（调用方不再重复截断）。</summary>
    internal const int MaxContentChars = 8_000;

    /// <summary>摘要产出的字符上限。</summary>
    internal const int MaxSummaryChars = 500;

    /// <summary>首轮调用的输出预算；推理型模型可能把全部预算耗在思考上，触发一次重试。</summary>
    private const int FirstAttemptMaxOutputTokens = 600;

    private readonly ILogger _logger = loggerFactory.CreateLogger<KnowledgeWikiSummarizer>();
    private readonly CompileLlmCacheHelper _cache =
        new(compileCaches, ragOptions, timeProvider, loggerFactory.CreateLogger<KnowledgeWikiSummarizer>());

    public async Task<AiKnowledgeWikiResult> SummarizeAsync(AiKnowledgeWikiRequest request,
        CancellationToken ct = default)
    {
        var content = request.Content.Length <= MaxContentChars ? request.Content : request.Content[..MaxContentChars];
        var model = await ResolveModelAsync(ct).ConfigureAwait(false);
        if (model is null)
        {
            Log.ModelMissing(_logger);
            return new AiKnowledgeWikiResult(null, null, "无可用聊天模型");
        }

        var promptText = BuildPrompt(request, content);
        var cached = await _cache.TryGetAsync<AiKnowledgeWikiResult>(
            CompileLlmCacheHelper.KindWiki, model.ModelKey,
            AiKnowledgeCompilePromptVersions.WikiV1, promptText, ct).ConfigureAwait(false);
        if (cached is { Note: null, Summary: not null })
        {
            return cached with { Note = null };
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var client = clientProvider.GetClient(model);
            var prompt = new ChatMessage(ChatRole.User, promptText);
            // 推理型模型会把首轮预算全部耗在思考上导致正文为空，由统一口径关闭推理并抬升预算重试。
            var invocation = await AiStructuredInvoker.InvokeAsync(client, prompt, FirstAttemptMaxOutputTokens,
                text => ParseReply(text).Summary is not null, perCallTimeout: TimeSpan.FromSeconds(30), ct: ct)
                .ConfigureAwait(false);

            await RecordAsync(request.OwnerUserId, model, startedAt, invocation.InputTokens,
                invocation.OutputTokens, success: true).ConfigureAwait(false);
            if (invocation.Attempts > 1)
            {
                Log.RetryForUnusableOutput(_logger, model.ModelKey);
            }

            var (summary, keywords) = ParseReply(invocation.Text);
            if (summary is null)
            {
                Log.LogParseFailed(_logger, model.ModelKey);
                return new AiKnowledgeWikiResult(null, keywords, "模型输出无法解析");
            }

            var result = new AiKnowledgeWikiResult(summary, keywords, Note: null);
            await _cache.SetAsync(CompileLlmCacheHelper.KindWiki, model.ModelKey,
                AiKnowledgeCompilePromptVersions.WikiV1, promptText, result,
                invocation.InputTokens, invocation.OutputTokens, ct).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            await RecordAsync(request.OwnerUserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.LogSummarizeFailed(_logger, ex, model.ModelKey, "timeout");
            return new AiKnowledgeWikiResult(null, null, "摘要调用超时");
        }
        catch (Exception ex)
        {
            await RecordAsync(request.OwnerUserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.LogSummarizeFailed(_logger, ex, model.ModelKey, "error");
            return new AiKnowledgeWikiResult(null, null, "摘要调用失败");
        }
    }

    /// <summary>摘要提示词：标题定位 + 正文，要求一句话摘要与 3~5 个关键词的 JSON。</summary>
    private static string BuildPrompt(AiKnowledgeWikiRequest request, string content)
    {
        var prompt = new System.Text.StringBuilder();
        prompt.AppendLine("你是知识库内容摘要器。请阅读下列材料，输出一句话摘要与关键词。");
        prompt.AppendLine("只输出 JSON，格式为 {\"summary\":\"...\",\"keywords\":\"a,b,c\"}：summary 不超过 120 字、覆盖材料要点；keywords 为 3 到 5 个逗号分隔的关键词；不要输出任何解释。");
        prompt.AppendLine();
        prompt.AppendLine("标题：").AppendLine(request.Title);
        if (!string.IsNullOrWhiteSpace(request.SectionTitle))
        {
            prompt.AppendLine("章节：").AppendLine(request.SectionTitle);
        }

        prompt.AppendLine();
        prompt.AppendLine("正文：").AppendLine(content);
        return prompt.ToString();
    }

    /// <summary>
    /// 解析模型输出：JSON 合法时取 summary/keywords；JSON 缺失时才把纯文本整段作为摘要兜底
    /// （仍限制长度），避免把 JSON 原文当成摘要下发。
    /// </summary>
    private static (string? Summary, string? Keywords) ParseReply(string? raw)
    {
        var json = AiJsonReplyExtractor.Extract(raw);
        if (json is not null)
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(json);
                var root = document.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    string? summary = null;
                    string? keywords = null;
                    foreach (var property in root.EnumerateObject())
                    {
                        if (property.Value.ValueKind != System.Text.Json.JsonValueKind.String)
                        {
                            continue;
                        }

                        var value = property.Value.GetString()?.Trim();
                        if (string.IsNullOrWhiteSpace(value))
                        {
                            continue;
                        }

                        if (string.Equals(property.Name, "summary", StringComparison.Ordinal))
                        {
                            summary = value.Length <= MaxSummaryChars ? value : value[..MaxSummaryChars];
                        }
                        else if (string.Equals(property.Name, "keywords", StringComparison.Ordinal))
                        {
                            keywords = value.Length <= MaxSummaryChars ? value : value[..MaxSummaryChars];
                        }
                    }

                    // JSON 存在但没有 summary：视为未按契约产出，不把 JSON 原文当摘要兜底。
                    return (summary, keywords);
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // 落到下方纯文本兜底
            }
        }

        var text = raw?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, null);
        }

        return text.Length <= MaxSummaryChars ? (text, null) : (text[..MaxSummaryChars], null);
    }

    /// <summary>默认聊天模型；无可用模型返回 null（由调用方降级为空产物）。</summary>
    private async Task<AiModelDescriptor?> ResolveModelAsync(CancellationToken ct)
    {
        var chatModels = (await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false))
            .Where(model => model.ModelType == AiModelTypes.Chat)
            .ToArray();
        if (chatModels.Length == 0)
        {
            return null;
        }

        return chatModels.FirstOrDefault(candidate => candidate.IsDefault) ?? chatModels[0];
    }

    /// <summary>按 Compile 场景记一行（含重试轮次的累计用量）；写失败只告警，不影响编译主流程。</summary>
    private Task RecordAsync(long userId, AiModelDescriptor model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Compile,
                startedAt, input, output, success, CancellationToken.None);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "没有可用的聊天模型，Wiki 摘要已跳过")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Wiki 摘要输出不可用（模型 {ModelKey}），已重试一次")]
        public static partial void RetryForUnusableOutput(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Wiki 摘要输出无法解析（模型 {ModelKey}），本条不产出摘要")]
        public static partial void LogParseFailed(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Wiki 摘要失败（模型 {ModelKey}，原因 {Reason}），本条不产出摘要")]
        public static partial void LogSummarizeFailed(ILogger logger, Exception exception, string modelKey, string reason);
    }
}
