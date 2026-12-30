namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 单条缓存命中结果：向量 + 实际送入模型的 token 数与是否裁剪。
/// <para>
/// <see cref="EffectiveTokens"/> 为 null 表示该次输入未单独计量（完整输入，长度即原文），
/// 非 null 时为裁剪后实际送入模型的 token 数。裁剪信息随向量一起落缓存，是为了让调用方精确还原
/// "这条向量对应的是完整输入还是裁剪后的输入"，避免把裁剪向量当成完整原文的向量继续使用。
/// </para>
/// </summary>
public sealed record CachedEmbedding(float[] Vector, int? EffectiveTokens, bool Truncated);

/// <summary>
/// Embedding 缓存端口：按「模型标识 + 调用方给定的缓存键」缓存向量，避免重复输入反复调用 embedding 模型。
/// <para>
/// 缓存内容是<b>向量</b>而非原文；键由调用方生成（含命名空间与哈希），本身不可逆推原文（R-06）；不缓存检索结果。
/// </para>
/// <para>
/// <b>失败语义</b>：缓存不可用（Redis 抖动/序列化失败）必须退化为"不缓存，直接调模型"，
/// 绝不抛出——缓存是加速环节，不能击穿索引与检索。
/// </para>
/// </summary>
public interface IEmbeddingCache
{
    /// <summary>
    /// 批量读取：返回命中的缓存键 → 结果映射（未命中的键不出现在结果中）。
    /// <paramref name="cacheKeys"/> 与返回的键一一对应（按键匹配，不按下标）。
    /// </summary>
    Task<IReadOnlyDictionary<string, CachedEmbedding>> GetManyAsync(string modelKey,
        IReadOnlyList<string> cacheKeys, CancellationToken ct = default);

    /// <summary>批量写入；失败只影响命中率，由实现内部吞掉并降级。</summary>
    Task SetManyAsync(string modelKey, IReadOnlyDictionary<string, CachedEmbedding> vectors,
        CancellationToken ct = default);
}
