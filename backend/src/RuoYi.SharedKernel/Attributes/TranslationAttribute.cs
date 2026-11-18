namespace RuoYi.SharedKernel.Attributes;

/// <summary>
/// 内置翻译类型（键值与源 TransConstant 一致）。
/// 扩展类型不在此枚举中：直接用字符串键标注 <see cref="TranslationAttribute"/>，
/// 由模块提供对应的翻译实现（对应源 @TranslationType 声明式扩展）。
/// </summary>
public enum TranslationType
{
    /// <summary>字典值 → 字典标签（键 dict_type_to_label）</summary>
    DICT_LABEL,

    /// <summary>用户ID → 账号（键 user_id_to_name）</summary>
    USER_ID_TO_NAME,

    /// <summary>用户ID → 昵称（键 user_id_to_nickname）</summary>
    USER_ID_TO_NICKNAME,

    /// <summary>部门ID → 部门名称（键 dept_id_to_name）</summary>
    DEPT_ID_TO_NAME,

    /// <summary>OSS ID → 访问URL（键 oss_id_to_url）</summary>
    OSS_ID_TO_URL
}

/// <summary>翻译类型键（与源 TransConstant 的字符串常量 1:1）</summary>
public static class TranslationTypes
{
    /// <summary>字典值 → 字典标签</summary>
    public const string DICT_TYPE_TO_LABEL = "dict_type_to_label";

    /// <summary>用户ID → 账号</summary>
    public const string USER_ID_TO_NAME = "user_id_to_name";

    /// <summary>用户ID → 昵称</summary>
    public const string USER_ID_TO_NICKNAME = "user_id_to_nickname";

    /// <summary>部门ID → 部门名称</summary>
    public const string DEPT_ID_TO_NAME = "dept_id_to_name";

    /// <summary>OSS ID → 访问URL</summary>
    public const string OSS_ID_TO_URL = "oss_id_to_url";
}

/// <summary>翻译类型枚举 ↔ 类型键的映射</summary>
public static class TranslationTypeExtensions
{
    /// <summary>取枚举对应的类型键（翻译实现按此键注册）</summary>
    public static string ToKey(this TranslationType type) => type switch
    {
        TranslationType.DICT_LABEL => TranslationTypes.DICT_TYPE_TO_LABEL,
        TranslationType.USER_ID_TO_NAME => TranslationTypes.USER_ID_TO_NAME,
        TranslationType.USER_ID_TO_NICKNAME => TranslationTypes.USER_ID_TO_NICKNAME,
        TranslationType.DEPT_ID_TO_NAME => TranslationTypes.DEPT_ID_TO_NAME,
        TranslationType.OSS_ID_TO_URL => TranslationTypes.OSS_ID_TO_URL,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "未定义翻译类型键")
    };
}

/// <summary>
/// 翻译标记（对应源 @Translation(type, mapper, other)）：
/// 标注在**输出字段**上，翻译结果在响应写出前由 Api 的翻译回填管线批量写入该字段；
/// 原始值取自 <see cref="Mapper"/> 指向的来源字段（缺省时取"属性名去掉 Tag 后缀"的同名属性）。
/// 例：<c>[Translation(TranslationType.USER_ID_TO_NICKNAME, Mapper = "UserId")]</c>；
/// 扩展类型：<c>[Translation("flow_category_id_to_name", Mapper = "Category")]</c>。
/// 序列化器只读取已回填的值，不在序列化回调内访问数据库。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class TranslationAttribute : Attribute
{
    /// <summary>以内置类型标注</summary>
    /// <param name="type">内置翻译类型</param>
    public TranslationAttribute(TranslationType type)
    {
        Type = type;
        TypeKey = type.ToKey();
    }

    /// <summary>以自定义类型键标注（键由模块自定义，需存在同键的翻译实现）</summary>
    /// <param name="typeKey">翻译类型键</param>
    public TranslationAttribute(string typeKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeKey);
        TypeKey = typeKey;
    }

    /// <summary>翻译类型键（派发翻译实现的依据）</summary>
    public string TypeKey { get; }

    /// <summary>内置类型（自定义类型键标注时为 null）</summary>
    public TranslationType? Type { get; }

    /// <summary>来源字段名（对应源 mapper），为空则取同名去掉 Tag 后缀的属性</summary>
    public string? Mapper { get; set; }

    /// <summary>附加参数（对应源 other：字典类型、扩展实现的自定义分组参数等）</summary>
    public string? Other { get; set; }

    /// <summary>字典类型（<see cref="Other"/> 的语义别名，Type = DICT_LABEL 时必填）</summary>
    public string? DictType
    {
        get => Other;
        set => Other = value;
    }
}
