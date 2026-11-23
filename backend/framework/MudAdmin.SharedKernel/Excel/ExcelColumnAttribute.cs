namespace MudAdmin.SharedKernel.Excel;

/// <summary>
/// Excel 列映射标记（对应源 Fesod 的 @ExcelProperty + @ExcelDictFormat/@ExcelRequired）。
/// 位于 SharedKernel：契约层 VO 标注 + 基础设施导出实现读取，均可引用。
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class ExcelColumnAttribute(string name) : Attribute
{
    /// <summary>列标题（导入时按该名称匹配列）</summary>
    public string Name { get; } = name;

    /// <summary>列顺序（升序；未设置时按属性声明顺序）</summary>
    public int Order { get; set; }

    /// <summary>是否必填（导入时为空即视为错误）</summary>
    public bool Required { get; set; }

    /// <summary>导出：字典类型（如 sys_normal_disable，经 IDictService 转标签）</summary>
    public string? DictType { get; set; }

    /// <summary>
    /// 导出/导入：固定转换表达式（对应源 @ExcelDictFormat(readConverterExp)），
    /// 形如 "0=正常,1=停用"；导入时按标签反查值。
    /// </summary>
    public string? ReadConverterExp { get; set; }

    /// <summary>日期格式（仅 DateTime 生效，默认 yyyy-MM-dd HH:mm:ss）</summary>
    public string DateFormat { get; set; } = "yyyy-MM-dd HH:mm:ss";
}
