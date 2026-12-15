using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 记忆向量生成端口（实现见 MudAdmin.Ai）：
/// 复用 <c>IEmbeddingClient</c> 与默认 Embedding 模型，返回 JSON 浮点数组；
/// 无可用向量模型或调用失败时返回 null（记忆仍可保存，召回退化为关键词匹配）。
/// </summary>
public interface IAiMemoryEmbeddingProvider
{
    /// <summary>为记忆正文生成向量（失败返回 null，不抛异常）；传入用量上下文时按该场景记账</summary>
    Task<string?> TryEmbedAsync(string content, CancellationToken ct = default, AiUsageContext? usage = null);

    /// <summary>为召回查询生成向量（失败返回 null）；传入用量上下文时按该场景记账</summary>
    Task<IReadOnlyList<float>?> TryEmbedQueryAsync(string query, CancellationToken ct = default,
        AiUsageContext? usage = null);
}

/// <summary>
/// 未装配 AI 适配器时的空实现（如 JobWorker、模块 DI 冒烟）：
/// 记忆写入不生成向量、召回退化为关键词匹配，不影响主链路。
/// </summary>
public sealed class NullAiMemoryEmbeddingProvider : IAiMemoryEmbeddingProvider
{
    public Task<string?> TryEmbedAsync(string content, CancellationToken ct = default,
            AiUsageContext? usage = null)
        => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<float>?> TryEmbedQueryAsync(string query, CancellationToken ct = default,
            AiUsageContext? usage = null)
        => Task.FromResult<IReadOnlyList<float>?>(null);
}
