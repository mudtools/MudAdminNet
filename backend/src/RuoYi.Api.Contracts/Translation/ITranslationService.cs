using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Api.Contracts.Translation;

/// <summary>
/// 字段翻译端口（对应源 common-translation 的 TranslationService）。
/// 序列化期由 [Translation] 元数据驱动调用；实现位于 Infrastructure（数据源为 sys_dict_data/sys_user/sys_dept/sys_oss）。
/// 置于契约层：表示层（Api 序列化管线）与基础设施层均可依赖，避免表示层反向引用实现程序集。
/// </summary>
public interface ITranslationService
{
    /// <summary>按翻译类型解析 source（source 为 mapper 字段的原始值）</summary>
    Task<string?> TranslateAsync(TranslationType type, string? source, string? dictType, CancellationToken ct = default);
}
