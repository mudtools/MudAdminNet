using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// Rerank 适配器：兼容 Cohere / Jina / TEI 等 <c>POST {baseUrl}/rerank</c> 协议。
/// <para>
/// 模型连接信息复用「AI 模型配置」中的 Rerank 类型资产；响应同时兼容
/// <c>{"results":[...]}</c>、<c>{"data":[...]}</c> 与根数组三种形态。
/// 非对话链路不占对话配额（方案 D-3）；其余调用失败向上抛出，由检索器决定降级为融合原顺序。
/// 成功/失败均按检索场景落一行 <c>sys_ai_usage</c>（上游不回传 token，恒为 0；
/// 归因取用量上下文的 <c>UserId</c>，缺省回退当前登录用户）。
/// </para>
/// </summary>
public sealed partial class OpenAiRerankClient(
    ISysAiModelRepository repository,
    IOptionsMonitor<AiOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<OpenAiRerankClient> logger,
    IServiceProvider services) : IRerankClient
{
    public const string HttpClientName = "mudadmin-rerank";

    public async Task<AiRerankResult> RerankAsync(string modelKey, string query, IReadOnlyList<string> documents,
        int topN, AiUsageContext? usage = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new DomainException("重排查询文本不能为空");
        }
        if (documents.Count == 0)
        {
            return new AiRerankResult([]);
        }

        var model = await repository.GetByKeyAsync(modelKey, ct)
                    ?? throw new ServiceException($"Rerank 模型「{modelKey}」不存在");
        if (!string.Equals(model.ModelType, AiModelTypes.Rerank, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(model.Status, "0", StringComparison.Ordinal))
        {
            throw new ServiceException($"Rerank 模型「{modelKey}」不可用或类型不正确");
        }

        var descriptor = AiModelRegistry.ToDescriptor(model);
        var usageRecorder = services.GetService<IAiUsageRecorder>();
        // 归因优先用量上下文；无上下文时回退当前登录用户（例如后台任务则为 0）
        var userId = usage?.UserId ?? services.GetService<ICurrentUser>()?.UserId;

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var timeoutSeconds = AiModelConnection.GetTimeoutSeconds(descriptor, options.CurrentValue);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            using var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(model.BaseUrl))
            {
                Content = JsonContent.Create(new
                {
                    model = model.ModelName,
                    query,
                    documents,
                    top_n = Math.Clamp(topN, 1, documents.Count)
                })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                AiModelConnection.ResolveApiKey(descriptor));

            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                Log.LogRerankFailed(logger, model.ModelKey, (int)response.StatusCode);
                throw new ServiceException($"Rerank 模型「{modelKey}」调用失败（HTTP {(int)response.StatusCode}）");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var body = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
            var items = ParseItems(body.RootElement, documents.Count);
            await RecordAsync(usageRecorder, userId ?? 0, model, startedAt, success: true);
            Log.LogRerankCompleted(logger, model.ModelKey, documents.Count, items.Count);
            return new AiRerankResult(items);
        }
        catch
        {
            // 调用方主动取消不落失败行；单次超时按失败计
            if (!ct.IsCancellationRequested)
            {
                await RecordAsync(usageRecorder, userId ?? 0, model, startedAt, success: false);
            }
            throw;
        }
    }

    /// <summary>按检索场景记一行（上游不回传 token，恒为 0）；写失败只告警，不影响重排结果。</summary>
    private static Task RecordAsync(IAiUsageRecorder? recorder, long userId, SysAiModel model, long startedAt,
        bool success)
        => recorder is null
            ? Task.CompletedTask
            : recorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Retrieval,
                startedAt, 0, 0, success, CancellationToken.None);

    /// <summary>拼接重排端点（缺省补 <c>/rerank</c>）；连通性探测复用同一口径</summary>
    internal static Uri BuildEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.TrimEnd('/');
        return new Uri(trimmed.EndsWith("/rerank", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + "/rerank", UriKind.Absolute);
    }

    /// <summary>解析三种常见响应形态；下标越界或分数非有限值的条目直接丢弃。</summary>
    private static List<AiRerankItem> ParseItems(JsonElement root, int documentCount)
    {
        JsonElement array;
        if (root.ValueKind == JsonValueKind.Array)
        {
            array = root;
        }
        else if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            array = results;
        }
        else if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            array = data;
        }
        else
        {
            return [];
        }

        var items = new List<AiRerankItem>(array.GetArrayLength());
        foreach (var element in array.EnumerateArray())
        {
            if (!element.TryGetProperty("index", out var indexElement) || !indexElement.TryGetInt32(out var index)
                || index < 0 || index >= documentCount)
            {
                continue;
            }
            var scoreElement = element.TryGetProperty("relevance_score", out var relevance)
                ? relevance
                : element.TryGetProperty("score", out var score) ? score : default;
            if (scoreElement.ValueKind != JsonValueKind.Number || !scoreElement.TryGetDouble(out var value)
                || !double.IsFinite(value))
            {
                continue;
            }
            items.Add(new AiRerankItem(index, Math.Clamp(value, 0d, 1d)));
        }
        return items;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Rerank 模型 {ModelKey} 调用失败（HTTP {StatusCode}）")]
        public static partial void LogRerankFailed(ILogger logger, string? modelKey, int statusCode);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Rerank 模型 {ModelKey} 已重排 {CandidateCount} 条候选，返回 {ItemCount} 条")]
        public static partial void LogRerankCompleted(ILogger logger, string? modelKey, int candidateCount, int itemCount);
    }
}
