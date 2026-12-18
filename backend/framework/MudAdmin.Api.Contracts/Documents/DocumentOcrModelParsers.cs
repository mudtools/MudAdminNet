namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文档抽取相关枚举名的严格解析入口（大小写无关匹配）：
/// 非法值不在此吞掉（回退默认会让“配置写错”变成静默降级），由
/// <c>ConfigConsistencyValidator</c> 在启动期拒绝；无法识别即抛。
/// </summary>
internal static class StrictEnumNameParser
{
    public static TEnum Parse<TEnum>(string? value, TEnum fallback, string displayName)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return Enum.TryParse<TEnum>(value.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(value), value, displayName);
    }

    public static bool IsValid<TEnum>(string? value)
        where TEnum : struct, Enum
        => string.IsNullOrWhiteSpace(value)
           || (Enum.TryParse<TEnum>(value.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed));
}

/// <summary>
/// OCR 模型规格解析入口：附件与索引路径共用，非法值不吞掉（由 ConfigConsistencyValidator 在启动期拒绝），无法识别即抛。
/// </summary>
public static class DocumentOcrModelSizeParser
{
    /// <summary>默认规格：Small（成本与质量折中）。</summary>
    public const string Default = "Small";

    /// <summary>严格解析；<paramref name="value"/> 为空时取默认。</summary>
    /// <exception cref="ArgumentOutOfRangeException">取值不在 Tiny/Small/Medium 内。</exception>
    public static DocumentOcrModelSize Parse(string? value)
        => StrictEnumNameParser.Parse<DocumentOcrModelSize>(value, DocumentOcrModelSize.Small,
            "OcrModelSize 只能是 Tiny / Small / Medium");

    /// <summary>宽松判定（配置校验用）：能否解析为合法规格。</summary>
    public static bool IsValid(string? value) => StrictEnumNameParser.IsValid<DocumentOcrModelSize>(value);
}

/// <summary>
/// <see cref="OcrBackendKind"/> 解析的唯一入口：
/// 非法值不在此吞掉（回退默认会让“配置写错”变成静默降级），由
/// <c>ConfigConsistencyValidator</c> 在启动期拒绝；此处只做大小写无关匹配，无法识别即抛。
/// </summary>
public static class OcrBackendKindParser
{
    /// <summary>严格解析；<paramref name="value"/> 为空时取默认 <see cref="OcrBackendKind.Cpu"/>。</summary>
    /// <exception cref="ArgumentOutOfRangeException">取值不在 Cpu/Auto/Vulkan/Metal 内。</exception>
    public static OcrBackendKind Parse(string? value)
        => StrictEnumNameParser.Parse<OcrBackendKind>(value, OcrBackendKind.Cpu,
            "Ocr:Backend 只能是 Cpu / Auto / Vulkan / Metal");

    /// <summary>宽松判定（配置校验用）：能否解析为合法后端。</summary>
    public static bool IsValid(string? value) => StrictEnumNameParser.IsValid<OcrBackendKind>(value);
}
