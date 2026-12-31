namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 旧版二进制 Office 格式的前置拒绝文案：这类格式当前解析器不支持，必须在入库前给出可操作的转换指引，
/// 而不是等抽取阶段抛出技术性异常。
/// </summary>
public static class LegacyOfficeFormats
{
    /// <summary>
    /// 旧版 Office 扩展名到目标格式的映射（含前导点，大小写不敏感）。
    /// 后端拒绝与前端上传预检共用该唯一来源，避免两端各维护一份映射而漂移。
    /// </summary>
    public static IReadOnlyDictionary<string, string> Targets { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".doc"] = ".docx",
            [".xls"] = ".xlsx",
            [".ppt"] = ".pptx"
        };

    /// <summary>是否为受控识别的旧版 Office 扩展名。</summary>
    public static bool IsLegacy(string? extension)
        => !string.IsNullOrEmpty(extension) && Targets.ContainsKey(extension);

    /// <summary>返回中文拒绝文案；不是旧版 Office 格式时返回 null。</summary>
    public static string? RejectionMessage(string? extension)
        => Targets.TryGetValue(extension ?? string.Empty, out var target)
            ? $"不支持旧版 Office 格式 {extension}，请先转换为 {target} 后上传"
            : null;
}
