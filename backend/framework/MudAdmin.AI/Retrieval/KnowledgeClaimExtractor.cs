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
/// 编译期原子事实 Claim 抽取适配器：按批分段调用默认聊天模型并解析 JSON。
/// 只返回模型原始抽取项，逐字证据门与限额由知识模块统一执行；模型不可用/解析失败返回 <c>Succeeded=false</c>。
/// </summary>
public sealed partial class KnowledgeClaimExtractor(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    ILoggerFactory loggerFactory,
    IEnumerable<IAiKnowledgeCompileCache> compileCaches,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeClaimExtractor
{
    private const int FirstAttemptMaxOutputTokens = 4_000;
    private const int RetryMaxOutputTokens = 8_000;

    private readonly ILogger _logger = loggerFactory.CreateLogger<KnowledgeClaimExtractor>();
    private readonly CompileLlmCacheHelper _cache =
        new(compileCaches, ragOptions, timeProvider, loggerFactory.CreateLogger<KnowledgeClaimExtractor>());

    public async Task<AiKnowledgeClaimExtractResult> ExtractAsync(AiKnowledgeClaimExtractRequest request,
        CancellationToken ct = default)
    {
        var chunks = request.Chunks.Where(chunk => !string.IsNullOrWhiteSpace(chunk.Content)).ToArray();
        if (chunks.Length == 0)
        {
            return new AiKnowledgeClaimExtractResult([], true);
        }

        var model = await ResolveModelAsync(ct).ConfigureAwait(false);
        if (model is null)
        {
            Log.ModelMissing(_logger);
            return new AiKnowledgeClaimExtractResult([], false, "无可用聊天模型");
        }

        var normalizedRequest = request with { Chunks = chunks };
        var promptText = BuildPrompt(normalizedRequest);
        var cached = await _cache.TryGetAsync<List<AiKnowledgeExtractedClaim>>(
            CompileLlmCacheHelper.KindClaim, model.ModelKey,
            AiKnowledgeCompilePromptVersions.ClaimExtractV1, promptText, ct).ConfigureAwait(false);
        if (cached is not null)
        {
            return new AiKnowledgeClaimExtractResult(cached, true);
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var client = clientProvider.GetClient(model);
            var prompt = new ChatMessage(ChatRole.User, promptText);
            var invocation = await AiStructuredInvoker.InvokeAsync(client, prompt, FirstAttemptMaxOutputTokens,
                    text => ParseClaims(text) is not null,
                    retryMaxOutputTokens: RetryMaxOutputTokens,
                    perCallTimeout: TimeSpan.FromSeconds(60), ct: ct)
                .ConfigureAwait(false);

            await RecordAsync(request.OwnerUserId, model, startedAt, invocation.InputTokens,
                invocation.OutputTokens, success: true).ConfigureAwait(false);
            var claims = ParseClaims(invocation.Text);
            if (claims is null)
            {
                Log.ParseFailed(_logger, model.ModelKey);
                return new AiKnowledgeClaimExtractResult([], false, "Claim 抽取结果无法解析");
            }

            await _cache.SetAsync(CompileLlmCacheHelper.KindClaim, model.ModelKey,
                AiKnowledgeCompilePromptVersions.ClaimExtractV1, promptText, claims,
                invocation.InputTokens, invocation.OutputTokens, ct).ConfigureAwait(false);
            return new AiKnowledgeClaimExtractResult(claims, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            await RecordAsync(request.OwnerUserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.ExtractFailed(_logger, ex, model.ModelKey, "timeout");
            return new AiKnowledgeClaimExtractResult([], false, "Claim 抽取调用超时");
        }
        catch (Exception ex)
        {
            await RecordAsync(request.OwnerUserId, model, startedAt, 0, 0, success: false).ConfigureAwait(false);
            Log.ExtractFailed(_logger, ex, model.ModelKey, "error");
            return new AiKnowledgeClaimExtractResult([], false, "Claim 抽取调用失败");
        }
    }

    private static string BuildPrompt(AiKnowledgeClaimExtractRequest request)
    {
        var perChunk = Math.Clamp(request.PerChunkLimit <= 0 ? 12 : request.PerChunkLimit, 1, 32);
        var maxQuote = Math.Clamp(request.MaxQuoteChars <= 0 ? 512 : request.MaxQuoteChars, 64, 1_024);
        var chunkLines = string.Join('\n', request.Chunks.Select(chunk =>
            $"- [chunk {chunk.ChunkId.ToString(CultureInfo.InvariantCulture)}] "
            + $"{(string.IsNullOrWhiteSpace(chunk.Heading) ? "" : $"({chunk.Heading}) ")}{chunk.Content}"));
        return $$"""
你是知识库原子事实抽取器。请从给定分段中抽取可独立成立的原子事实声明。
规则：
1. 每条事实必须包含 statement（一句话事实陈述，不超过 500 字）、quote（支撑该事实的原文逐字片段，不超过 {{maxQuote}} 字，不得改写）、chunkId（来源分段数字编号）。
2. 只能使用分段列表中打印的 chunkId，不得编造编号；quote 必须逐字摘自该 chunkId 对应的正文。
3. 每个分段最多抽取 {{perChunk}} 条最重要的事实；没有可抽取事实时输出 {"claims":[]}。
4. 只输出 JSON 对象，不要输出 Markdown 或解释：{"claims":[{"chunkId":123,"statement":"...","quote":"..."}]}

分段列表：
{{chunkLines}}
""";
    }

    internal static List<AiKnowledgeExtractedClaim>? ParseClaims(string? raw)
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
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("claims", out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var claims = new List<AiKnowledgeExtractedClaim>();
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                var chunkId = ReadChunkId(item);
                var statement = item.TryGetProperty("statement", out var statementElement)
                    && statementElement.ValueKind == JsonValueKind.String
                    ? statementElement.GetString()?.Trim()
                    : null;
                var quote = item.TryGetProperty("quote", out var quoteElement)
                    && quoteElement.ValueKind == JsonValueKind.String
                    ? quoteElement.GetString() ?? ""
                    : "";
                if (chunkId <= 0 || string.IsNullOrWhiteSpace(statement))
                {
                    continue;
                }
                claims.Add(new AiKnowledgeExtractedClaim(chunkId, statement, quote));
            }

            return claims;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static long ReadChunkId(JsonElement item)
    {
        foreach (var name in new[] { "chunkId", "chunk_id" })
        {
            if (!item.TryGetProperty(name, out var element))
            {
                continue;
            }
            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var id))
            {
                return id;
            }
            if (element.ValueKind == JsonValueKind.String
                && long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }
        return 0;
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

    private Task RecordAsync(long userId, AiModelDescriptor model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Compile,
                startedAt, input, output, success, CancellationToken.None);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "没有可用的聊天模型，Claim 抽取已跳过")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim 抽取输出无法解析（模型 {ModelKey}），本批降级跳过")]
        public static partial void ParseFailed(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim 抽取失败（模型 {ModelKey}，原因 {Reason}），本批降级跳过")]
        public static partial void ExtractFailed(ILogger logger, Exception exception, string modelKey, string reason);
    }
}
