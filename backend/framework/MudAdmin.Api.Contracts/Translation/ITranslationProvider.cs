namespace MudAdmin.Api.Contracts.Translation;

/// <summary>
/// 翻译实现（对应源 TranslationInterface + 标注在实现类上的 @TranslationType）：
/// 每种翻译类型一个实现，按 <see cref="TypeKey"/> 注册进容器；
/// 业务模块实现本接口并注册即可新增翻译类型，无需改动共享内核。
/// </summary>
public interface ITranslationProvider
{
    /// <summary>翻译类型键（与 [Translation] 标注的键一致）</summary>
    string TypeKey { get; }

    /// <summary>翻译单个原始值；无法翻译返回 null</summary>
    /// <param name="source">原始值（可能是逗号分隔的多值）</param>
    /// <param name="other">附加参数（字典类型等）</param>
    /// <param name="ct">取消令牌</param>
    Task<string?> TranslateAsync(string source, string? other, CancellationToken ct = default);

    /// <summary>批量翻译，返回"原始值 → 译文"映射；无法翻译的值不出现在结果中</summary>
    /// <param name="sources">原始值集合</param>
    /// <param name="other">附加参数（字典类型等）</param>
    /// <param name="ct">取消令牌</param>
    Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(IReadOnlyCollection<string> sources, string? other,
        CancellationToken ct = default);
}
