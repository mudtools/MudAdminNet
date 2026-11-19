using System.ClientModel;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using OpenAI;

using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// MAF 的底层模型客户端提供者（Microsoft.Extensions.AI <see cref="IChatClient"/>）：
/// 用 OpenAI SDK 的 OpenAI 兼容端点（OpenAI/DeepSeek/通义兼容层/本地推理）产出 IChatClient，
/// 按配置指纹缓存，避免每次对话重建 HttpClient；配置变更（热更新）后自动重建。
/// 未启用/缺密钥时明确报错，不静默降级。
/// </summary>
public interface IAiChatClientProvider
{
    /// <summary>获取当前配置对应的 IChatClient</summary>
    IChatClient GetClient();
}

/// <inheritdoc />
public sealed class OpenAiChatClientProvider(IOptionsMonitor<AiOptions> options)
    : IAiChatClientProvider, IDisposable
{
    private readonly object _gate = new();
    private (string Fingerprint, IChatClient Client)? _current;

    public IChatClient GetClient()
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            throw new ServiceException("AI 能力未启用：请配置 Ai:Enabled=true 并注入模型密钥");
        }
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            throw new ServiceException("AI 密钥未配置：请通过 Ai:ApiKey 或环境变量注入");
        }
        if (string.IsNullOrWhiteSpace(settings.BaseUrl))
        {
            throw new ServiceException("AI 端点未配置：请设置 Ai:BaseUrl");
        }

        var fingerprint = string.Join('|', settings.BaseUrl, settings.Model, settings.ApiKey,
            settings.TimeoutSeconds);
        lock (_gate)
        {
            if (_current is { } cached && string.Equals(cached.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                return cached.Client;
            }

            _current?.Client?.Dispose();
            var client = Create(settings);
            _current = (fingerprint, client);
            return client;
        }
    }

    private static IChatClient Create(AiOptions settings)
    {
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(settings.BaseUrl),
            NetworkTimeout = TimeSpan.FromSeconds(Math.Max(5, settings.TimeoutSeconds)),
        };

        return new OpenAIClient(new ApiKeyCredential(settings.ApiKey!), clientOptions)
            .GetChatClient(settings.Model)
            .AsIChatClient();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _current?.Client?.Dispose();
            _current = null;
        }
    }
}
