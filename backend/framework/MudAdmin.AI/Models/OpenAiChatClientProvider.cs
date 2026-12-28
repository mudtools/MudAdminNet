using System.Collections.Concurrent;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Models;

/// <summary>
/// MAF 的底层模型客户端提供者（Microsoft.Extensions.AI <see cref="IChatClient"/>）：
/// 用 OpenAI SDK 的 OpenAI 兼容端点（OpenAI/DeepSeek/通义兼容层/本地推理）产出 IChatClient，
/// 按 <c>model_key</c> + 配置指纹缓存，避免每次对话重建 HttpClient；端点/密钥/超时变化即重建。
/// 未配置端点、或公网端点未配置密钥时明确报错（本地/私网端点允许空密钥），不静默降级。
/// </summary>
public interface IAiChatClientProvider
{
    /// <summary>获取指定模型的 IChatClient（同 key 指纹变化时释放旧实例并重建）</summary>
    IChatClient GetClient(AiModelDescriptor model);

    /// <summary>
    /// 构造一个<b>一次性</b>客户端：不读也不写 <c>GetClient</c> 的缓存，调用方负责 Dispose。
    /// 仅供草稿连通性测试等"模型尚未落库/标识不可信"的场景——<b>禁止</b>传入已被 <see cref="GetClient"/>
    /// 缓存的描述符，否则会出现同一模型两份连接。
    /// </summary>
    IChatClient CreateTransient(AiModelDescriptor model);

    /// <summary>释放某个模型的缓存连接（模型停用/删除时由注册表调用）</summary>
    void Release(string modelKey);
}

/// <inheritdoc />
public sealed partial class OpenAiChatClientProvider(
    IOptionsMonitor<AiOptions> options,
    IOutboundHttpClient outboundHttp,
    ILogger<OpenAiChatClientProvider> logger) : IAiChatClientProvider, IDisposable
{
    /// <summary>缓存键 = model_key（键空间受模型数量约束，不会无序增长）</summary>
    private readonly ConcurrentDictionary<string, CacheEntry> _clients = new(StringComparer.Ordinal);

    private readonly object _gate = new();

    private sealed record CacheEntry(string Fingerprint, IChatClient Client);

    public IChatClient GetClient(AiModelDescriptor model)
    {
        var fingerprint = Fingerprint(model);

        lock (_gate)
        {
            if (_clients.TryGetValue(model.ModelKey, out var cached)
                && string.Equals(cached.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                return cached.Client;
            }

            if (_clients.TryRemove(model.ModelKey, out var stale))
            {
                stale.Client.Dispose();
            }

            var client = Create(model);
            _clients[model.ModelKey] = new CacheEntry(fingerprint, client);
            return client;
        }
    }

    public IChatClient CreateTransient(AiModelDescriptor model) => Create(model);

    public void Release(string modelKey)
    {
        lock (_gate)
        {
            if (_clients.TryRemove(modelKey, out var cached))
            {
                cached.Client.Dispose();
            }
        }
    }

    private IChatClient Create(AiModelDescriptor model)
    {
        var settings = options.CurrentValue;
        var timeoutSeconds = AiModelConnection.GetTimeoutSeconds(model, settings);
        Log.LogClientCreated(logger, model.ModelKey, model.ModelName, model.BaseUrl, timeoutSeconds);

        var client = AiModelConnection.Create(model, settings,
            outboundHttp.CreateClient(OutboundClientKeys.AiModel));
        return client.GetChatClient(model.ModelName).AsIChatClient();
    }

    /// <summary>配置指纹（含密钥：轮换后立即重建，不等缓存过期）</summary>
    private static string Fingerprint(AiModelDescriptor model)
        => string.Join('|', model.ModelKey, model.BaseUrl, model.ModelName, model.ApiKey, model.TimeoutSeconds);

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var entry in _clients.Values)
            {
                entry.Client.Dispose();
            }
            _clients.Clear();
        }
    }


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "创建 AI 模型客户端：{ModelKey}（{ModelName} @ {BaseUrl}，超时 {Timeout}s）")]
        public static partial void LogClientCreated(ILogger logger, string? modelKey, string? modelName, string? baseUrl, int timeout);
    }
}
