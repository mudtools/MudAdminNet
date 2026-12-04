namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// Embedding 缓存端口（F-28）：按「模型标识 + 文本」缓存向量，避免重复问题反复调用 embedding 模型。
/// <para>
/// 缓存内容是<b>向量</b>而非原文，键为 <c>SHA256(文本)</c> 不可逆推（R-06）；不缓存检索结果。
/// </para>
/// <para>
/// <b>失败语义</b>：缓存不可用（Redis 抖动/序列化失败）必须退化为"不缓存，直接调模型"，
/// 绝不抛出——缓存是加速环节，不能击穿索引与检索。
/// </para>
/// </summary>
public interface IEmbeddingCache
{
    /// <summary>
    /// 批量读取：返回命中的文本 → 向量映射（未命中的文本不出现在结果中）。
    /// <paramref name="texts"/> 与返回的键一一对应（按文本匹配，不按下标）。
    /// </summary>
    Task<IReadOnlyDictionary<string, ReadOnlyMemory<float>>> GetManyAsync(string modelKey,
        IReadOnlyList<string> texts, CancellationToken ct = default);

    /// <summary>批量写入；失败只影响命中率，由实现内部吞掉并降级。</summary>
    Task SetManyAsync(string modelKey, IReadOnlyDictionary<string, ReadOnlyMemory<float>> vectors,
        CancellationToken ct = default);
}
