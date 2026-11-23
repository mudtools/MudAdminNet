namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// Excel 导入/导出资源闸门（配置节 <c>Excel</c>）：
/// 缺省即启用默认上限，超限返回中文业务错误而非 OOM。
/// 与 <c>docs/miniexcel-decision.md</c> 的"切流式阈值"互补：本配置是保护闸门，不是性能阈值。
/// </summary>
public sealed class ExcelOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Excel";

    /// <summary>单次导入最大数据行数</summary>
    public int MaxImportRows { get; set; } = 5000;

    /// <summary>单次导入最大文件字节数（默认 10MB）</summary>
    public long MaxImportBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>单次导出最大行数</summary>
    public int MaxExportRows { get; set; } = 50_000;

    /// <summary>体积上限的展示文案（控制器与导入器共用，避免两处各写一遍格式化逻辑）</summary>
    public string MaxImportBytesText => $"{MaxImportBytes / 1024d / 1024d:0.#}MB";
}
