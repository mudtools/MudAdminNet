namespace MudAdmin.SharedKernel.Numbering;

/// <summary>
/// 单据编号模板分段（强类型，DTO 与规范化 JSON 共用同一形状）。
/// 各 kind 只使用自己的字段，其余字段必须为空，避免同一列（如 value）承担多重语义。
/// </summary>
public sealed class BillCodeSegment
{
    /// <summary>分段类型（literal/date/field/serial/random/uuid）</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>literal：原样输出的文本</summary>
    public string? Value { get; init; }

    /// <summary>date：日期格式（白名单）</summary>
    public string? Format { get; init; }

    /// <summary>field：变量名（表单顶层标量字段）</summary>
    public string? Variable { get; init; }

    /// <summary>field：变量最大长度</summary>
    public int? MaxLength { get; init; }

    /// <summary>field：大小写转换（keep/upper/lower）</summary>
    public string? Case { get; init; }

    /// <summary>serial：流水位数</summary>
    public int? Width { get; init; }

    /// <summary>serial：起始值</summary>
    public long? Start { get; init; }

    /// <summary>serial：步长</summary>
    public int? Step { get; init; }

    /// <summary>serial：重置周期（none/daily/monthly/yearly）</summary>
    public string? Reset { get; init; }

    /// <summary>random：长度</summary>
    public int? Length { get; init; }

    /// <summary>random：字符集（numeric/alnum）</summary>
    public string? Charset { get; init; }
}
