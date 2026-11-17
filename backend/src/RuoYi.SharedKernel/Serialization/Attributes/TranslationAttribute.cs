namespace RuoYi.SharedKernel.Serialization.Attributes;

/// <summary>
/// 翻译类型（对应源 org.dromara.common.translation.constant.TransConstant：
/// DICT_TYPE_TO_LABEL / USER_ID_TO_NICKNAME / DEPT_ID_TO_NAME / OSS_ID_TO_URL）。
/// </summary>
public enum TranslationType
{
    /// <summary>字典值 → 字典标签（源 TransConstant.DICT_TYPE_TO_LABEL）</summary>
    DICT_LABEL,

    /// <summary>用户ID → 用户昵称</summary>
    USER_ID_TO_NICKNAME,

    /// <summary>部门ID → 部门名称</summary>
    DEPT_ID_TO_NAME,

    /// <summary>OSS ID → 访问URL</summary>
    OSS_ID_TO_URL
}

/// <summary>
/// 翻译标记（对应源 @Translation(type, mapper)）。
/// 与源一致：翻译结果写入带标记的属性（源端字段名以 Tag 结尾，目标端由 Mapper 指定来源字段）。
/// 例：<c>[Translation(TranslationType.DICT_LABEL, DictType = "test_key", Mapper = nameof(TestDemo.TestKey))]</c>
/// 回填时机：响应写出前由 Api 的 TranslationResultFilter 异步完成（TranslationWalker），
/// 序列化器只读取已回填的值，不在序列化回调内访问数据库。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class TranslationAttribute(TranslationType type) : Attribute
{
    public TranslationType Type { get; } = type;

    /// <summary>来源字段名（对应源 mapper = "xxx"），为空则取同名 + "Tag" 前缀字段</summary>
    public string? Mapper { get; set; }

    /// <summary>字典类型（Type = DICT_LABEL 时必填，源 @Translation 隐式读取的 DictType）</summary>
    public string? DictType { get; set; }
}