using System.ClientModel;
using System.Collections.Concurrent;
using System.Net;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using OpenAI;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Ai;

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

    /// <summary>本地推理服务不校验 Authorization，但 OpenAI SDK 的 ApiKeyCredential 不接受空串</summary>
    private const string KeylessPlaceholder = "EMPTY";

    private IChatClient Create(AiModelDescriptor model)
    {
        if (string.IsNullOrWhiteSpace(model.BaseUrl))
        {
            throw new ServiceException($"AI 模型「{model.DisplayName}」未配置端点，请联系管理员维护");
        }

        var apiKey = ResolveApiKey(model);

        // 模型级超时不得突破全局上限（Ai:TimeoutSeconds 是部署层护栏）
        var timeoutSeconds = Math.Max(AiOptions.MinTimeoutSeconds,
            Math.Min(model.TimeoutSeconds, options.CurrentValue.TimeoutSeconds));

        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(model.BaseUrl),
            NetworkTimeout = TimeSpan.FromSeconds(timeoutSeconds),
        };

        Log.LogClientCreated(logger, model.ModelKey, model.ModelName, model.BaseUrl, timeoutSeconds);

        return new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions)
            .GetChatClient(model.ModelName)
            .AsIChatClient();
    }

    /// <summary>
    /// 密钥解析：显式配置优先；留空仅在本地/私网端点放行（本地推理无需鉴权），
    /// 公网端点仍报"未配置密钥"——避免把配置遗漏变成上游 401。
    /// </summary>
    private static string ResolveApiKey(AiModelDescriptor model)
    {
        if (!string.IsNullOrWhiteSpace(model.ApiKey))
        {
            return model.ApiKey;
        }
        if (IsLocalEndpoint(new Uri(model.BaseUrl)))
        {
            return KeylessPlaceholder;
        }
        throw new ServiceException($"AI 模型「{model.DisplayName}」未配置密钥，请联系管理员维护");
    }

    /// <summary>
    /// 本地/私网端点判定：回环、RFC1918、链路本地、IPv6 ULA、单标签主机名（如 docker 服务名）、<c>.local</c>。
    /// 私网判定复用 <see cref="PublicAddressGuard.IsPrivate"/>（全仓唯一口径），不另写一份。
    /// </summary>
    private static bool IsLocalEndpoint(Uri uri)
    {
        if (uri.IsLoopback)
        {
            return true;
        }
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
        {
            return IPAddress.IsLoopback(ip) || PublicAddressGuard.IsPrivate(ip);
        }
        // 单标签主机名（ollama / vllm）/ mDNS 名称：公网不可解析，只可能是内网部署
        return !uri.Host.Contains('.') || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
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
