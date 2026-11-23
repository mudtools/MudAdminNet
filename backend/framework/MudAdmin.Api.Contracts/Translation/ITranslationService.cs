namespace MudAdmin.Api.Contracts.Translation;

/// <summary>
/// 字段翻译端口（对应源 common-translation 的 TranslationJsonFieldProcessor）：
/// 按类型键把翻译请求派发给已注册的 <see cref="ITranslationProvider"/>，
/// 批量接口供响应写出前一次性取数（消除逐字段 N+1）。
/// 置于契约层：表示层（Api 序列化管线）与基础设施层均可依赖，避免表示层反向引用实现程序集。
/// </summary>
public interface ITranslationService
{
    /// <summary>翻译单个原始值（未注册的类型返回 null）</summary>
    /// <param name="typeKey">翻译类型键</param>
    /// <param name="source">来源字段原始值（逗号分隔的多值由实现自行拆分）</param>
    /// <param name="other">附加参数（字典类型等）</param>
    /// <param name="ct">取消令牌</param>
    Task<string?> TranslateAsync(string typeKey, string? source, string? other = null, CancellationToken ct = default);

    /// <summary>批量翻译同一类型键（同一 other）下的原始值，返回"原始值 → 译文"映射；未命中的值不出现在结果中</summary>
    /// <param name="typeKey">翻译类型键</param>
    /// <param name="sources">来源字段原始值集合</param>
    /// <param name="other">附加参数（字典类型等）</param>
    /// <param name="ct">取消令牌</param>
    Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(string typeKey, IReadOnlyCollection<string> sources,
        string? other = null, CancellationToken ct = default);
}
