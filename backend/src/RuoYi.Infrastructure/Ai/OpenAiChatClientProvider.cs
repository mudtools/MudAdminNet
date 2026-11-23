using System.ClientModel;
using System.Collections.Concurrent;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using OpenAI;

using RuoYi.Application.Ai.Ports;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// MAF 的底层模型客户端提供者（Microsoft.Extensions.AI <see cref="IChatClient"/>）：
/// 用 OpenAI SDK 的 OpenAI 兼容端点（OpenAI/DeepSeek/通义兼容层/本地推理）产出 IChatClient，
/// 按 <c>model_key</c> + 配置指纹缓存，避免每次对话重建 HttpClient；端点/密钥/超时变化即重建。
/// 未配置端点或密钥时明确报错，不静默降级。
/// </summary>
public interface IAiChatClientProvider
{
    /// <summary>获取指定模型的 IChatClient（同 key 指纹变化时释放旧实例并重建）</summary>
    IChatClient GetClient(AiModelDescriptor model);

    /// <summary>释放某个模型的缓存连接（模型停用/删除时由注册表调用）</summary>
    void Release(string modelKey);
}

/// <inheritdoc />
public sealed partial class OpenAiChatClientProvider(
    IOptionsMonitor<AiOptions> options,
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
        if (string.IsNullOrWhiteSpace(model.ApiKey))
        {
            throw new ServiceException($"AI 模型「{model.DisplayName}」未配置密钥，请联系管理员维护");
        }
        if (string.IsNullOrWhiteSpace(model.BaseUrl))
        {
            throw new ServiceException($"AI 模型「{model.DisplayName}」未配置端点，请联系管理员维护");
        }

        // 模型级超时不得突破全局上限（Ai:TimeoutSeconds 是部署层护栏）
        var timeoutSeconds = Math.Max(AiOptions.MinTimeoutSeconds,
            Math.Min(model.TimeoutSeconds, options.CurrentValue.TimeoutSeconds));

        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(model.BaseUrl),
            NetworkTimeout = TimeSpan.FromSeconds(timeoutSeconds),
        };

        Log.LogClientCreated(logger, model.ModelKey, model.ModelName, model.BaseUrl, timeoutSeconds);

        return new OpenAIClient(new ApiKeyCredential(model.ApiKey!), clientOptions)
            .GetChatClient(model.ModelName)
            .AsIChatClient();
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
