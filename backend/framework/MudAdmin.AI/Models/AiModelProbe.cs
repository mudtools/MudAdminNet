using System.Net.Http.Headers;
using System.Net.Http.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Models;

/// <summary>
/// 模型连通性测试（POST /ai/model/test）：按用途做一次最小调用——
/// Chat 复用对话链路 <c>IChatClient</c>（<c>MaxOutputTokens=1</c>）、
/// Embedding 生成一条向量并校验维度、Rerank 用两条候选打 <c>POST /rerank</c>。
/// 失败时把上游摘要交给管理员排查（截断 200 字符）。
/// <para>
/// 两种入口共用一套代码路径：① 带端点与上游模型名 = 草稿（保存前验证，不落库、不记用量、不进客户端缓存）；
/// ② 只带主键 = 已落库模型（类型与维度以库中记录为准，顺带预热对话客户端）。
/// </para>
/// </summary>
public sealed partial class AiModelProbe(
    ISysAiModelRepository repository,
    IAiChatClientProvider clientProvider,
    IOptionsMonitor<AiOptions> options,
    IOutboundHttpClient outboundHttp,
    ILogger<AiModelProbe> logger) : IAiModelProbe
{
    /// <summary>上游错误摘要最大长度（避免把整段 HTML 错误页回传前端）</summary>
    private const int MaxMessageLength = 200;

    /// <summary>Embedding 探测用的最小输入</summary>
    private static readonly string[] EmbeddingProbeInputs = ["ping"];

    /// <summary>Rerank 探测用的最小候选</summary>
    private static readonly string[] RerankProbeDocuments = ["ping", "pong"];

    public async Task<AiModelTestResult> TestAsync(AiModelTestRequest request, CancellationToken ct = default)
    {
        // 已落库路径：模型不存在属调用错误（业务异常），不能伪装成"测试失败"
        SysAiModel? entity = null;
        if (!IsDraft(request))
        {
            if (request.Id is not { } id)
            {
                throw new ServiceException("请提供模型主键，或同时填写端点与上游模型名");
            }
            entity = await repository.GetAsync(id, ct) ?? throw new ServiceException("模型不存在");
        }

        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        try
        {
            // 已落库模型以库为准；草稿以请求用途为准（缺省 Chat）
            var modelType = entity?.ModelType ?? NormalizeModelType(request.ModelType);
            var descriptor = entity is null
                ? await BuildDraftAsync(request, modelType, ct)
                : AiModelRegistry.ToDescriptor(entity);

            switch (modelType)
            {
                case AiModelTypes.Embedding:
                    await PingEmbeddingAsync(descriptor, ct);
                    break;
                case AiModelTypes.Rerank:
                    await PingRerankAsync(descriptor, ct);
                    break;
                default:
                    await PingChatAsync(descriptor, entity is null, ct);
                    break;
            }

            return new AiModelTestResult(true, ElapsedMs(startedAt), null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 网络超时（HttpClient/NetworkTimeout）表现为取消异常：属"测不通"，不能变成接口级错误；
            // 只有调用方的 ct 真正取消（前端断开）才继续向上抛。
            Log.LogProbeTimedOut(logger, entity?.ModelKey ?? "(草稿)", request.ModelName, request.BaseUrl);
            return new AiModelTestResult(false, ElapsedMs(startedAt), "上游请求超时（未在配置的超时时间内返回）");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogProbeFailed(logger, ex, entity?.ModelKey ?? "(草稿)", request.ModelName, request.BaseUrl);
            return new AiModelTestResult(false, ElapsedMs(startedAt), Truncate(ex.Message));
        }
    }

    /// <summary>草稿判定：端点与上游模型名同时给出才算草稿（单给一个视为漏填，走已落库路径报错）</summary>
    private static bool IsDraft(AiModelTestRequest request)
        => !string.IsNullOrWhiteSpace(request.BaseUrl) && !string.IsNullOrWhiteSpace(request.ModelName);

    /// <summary>请求用途归一：缺省 Chat；非法值由领域层抛业务异常（会被转成测试失败摘要）</summary>
    private static string NormalizeModelType(string? modelType)
        => string.IsNullOrWhiteSpace(modelType) ? AiModelTypes.Chat : SysAiModel.NormalizeModelType(modelType);

    /// <summary>
    /// 草稿描述符：端点/模型名复用领域校验（<see cref="SysAiModel.ValidateEndpoint"/>，与保存同一口径）；
    /// 密钥显式优先，否则按主键回退已存密文（与"编辑时留空 = 不修改"同一语义）。
    /// </summary>
    private async Task<AiModelDescriptor> BuildDraftAsync(AiModelTestRequest request, string modelType,
        CancellationToken ct)
    {
        SysAiModel.ValidateEndpoint(request.BaseUrl, request.ModelName);

        var apiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
            ? request.ApiKey
            : request.Id is { } id ? (await repository.GetAsync(id, ct))?.ApiKey : null;

        return new AiModelDescriptor(
            request.Id ?? 0,
            "(草稿)",
            "草稿连通性测试",
            null,
            request.BaseUrl!.Trim(),
            request.ModelName!.Trim(),
            apiKey,
            request.TimeoutSeconds ?? SysAiModel.DefaultTimeoutSeconds,
            0,
            null,
            true,
            false,
            ModelType: modelType,
            Dimension: modelType == AiModelTypes.Embedding ? request.Dimension : null);
    }

    /// <summary>Chat：一次 MaxOutputTokens=1 的最小对话；草稿绝不进客户端缓存</summary>
    private async Task PingChatAsync(AiModelDescriptor descriptor, bool isDraft, CancellationToken ct)
    {
        if (isDraft)
        {
            using var transient = clientProvider.CreateTransient(descriptor);
            await PingChatAsync(transient, ct);
            return;
        }
        await PingChatAsync(clientProvider.GetClient(descriptor), ct);
    }

    private static Task<ChatResponse> PingChatAsync(IChatClient client, CancellationToken ct)
        => client.GetResponseAsync([new ChatMessage(ChatRole.User, "ping")],
            new ChatOptions { MaxOutputTokens = 1 }, ct);

    /// <summary>
    /// Embedding：一条最小向量，并校验上游返回维度与配置一致（维度错配会在知识库写入时才发现，测试期就要拦住）
    /// </summary>
    private async Task PingEmbeddingAsync(AiModelDescriptor descriptor, CancellationToken ct)
    {
        // 已落库模型以库中维度为准；草稿维度由请求写入描述符
        var dimension = descriptor.Dimension;
        if (dimension is not > 0)
        {
            throw new ServiceException("Embedding 模型必须填写大于 0 的输出维度");
        }

        var client = AiModelConnection.Create(descriptor, options.CurrentValue,
            outboundHttp.CreateClient(OutboundClientKeys.AiModel));
        var response = await client.GetEmbeddingClient(descriptor.ModelName)
            .GenerateEmbeddingsAsync(EmbeddingProbeInputs, options: null, ct);
        var actualDimension = response.Value.FirstOrDefault()?.ToFloats().Length ?? 0;
        if (actualDimension != dimension.Value)
        {
            throw new ServiceException(
                $"上游返回的向量维度与配置不一致（返回 {actualDimension}，配置 {dimension}）");
        }
    }

    /// <summary>Rerank：两条候选打 <c>POST {baseUrl}/rerank</c>，2xx 即视为可用（不解析排序结果）</summary>
    private async Task PingRerankAsync(AiModelDescriptor descriptor, CancellationToken ct)
    {
        var timeoutSeconds = AiModelConnection.GetTimeoutSeconds(descriptor, options.CurrentValue);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        using var message = new HttpRequestMessage(HttpMethod.Post,
            OpenAiRerankClient.BuildEndpoint(descriptor.BaseUrl))
        {
            Content = JsonContent.Create(new
            {
                model = descriptor.ModelName,
                query = "ping",
                documents = RerankProbeDocuments,
                top_n = RerankProbeDocuments.Length
            })
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            AiModelConnection.ResolveApiKey(descriptor));

        var client = outboundHttp.CreateClient(OutboundClientKeys.Rerank);
        using var response = await client.SendAsync(message, timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            throw new ServiceException($"Rerank 上游返回 HTTP {(int)response.StatusCode}");
        }
    }

    private static long ElapsedMs(long startedAt)
        => (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;

    private static string Truncate(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "上游未返回错误信息";
        }
        var text = message.Trim().ReplaceLineEndings(" ");
        return text.Length <= MaxMessageLength ? text : text[..MaxMessageLength] + "…";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型连通性测试超时：{ModelKey}（{ModelName} @ {BaseUrl}）")]
        public static partial void LogProbeTimedOut(ILogger logger, string? modelKey, string? modelName, string? baseUrl);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型连通性测试失败：{ModelKey}（{ModelName} @ {BaseUrl}）")]
        public static partial void LogProbeFailed(ILogger logger, Exception exception, string? modelKey, string? modelName, string? baseUrl);
    }
}
