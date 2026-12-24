using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.SharedKernel.Numbering;

/// <summary>
/// 单据编号模板值对象：解析、校验、规范化与渲染。
/// 纯函数（随机/UUID 段除外），随机源为 <see cref="RandomNumberGenerator"/>，时钟与时区由调用方传入。
/// 放在 SharedKernel 而非 Domain：ArchTests 要求 Domain 命名空间下所有非抽象类都必须是显式映射实体。
/// </summary>
public sealed partial class BillCodeTemplate
{
    /// <summary>模板最多段数</summary>
    public const int MaxSegments = 20;

    /// <summary>渲染结果最大长度（与业务列宽约定一致）</summary>
    public const int MaxRenderedLength = 64;

    /// <summary>literal 段最大长度</summary>
    public const int MaxLiteralLength = 50;

    /// <summary>字段段最大长度上限</summary>
    public const int MaxFieldLength = 32;

    /// <summary>字段段默认最大长度</summary>
    public const int DefaultFieldLength = 16;

    /// <summary>随机段长度范围</summary>
    public const int MinRandomLength = 4;

    /// <summary>随机段长度范围</summary>
    public const int MaxRandomLength = 32;

    /// <summary>流水位数上限（long 可安全承载 18 位）</summary>
    public const int MaxSerialWidth = 18;

    /// <summary>日期格式白名单（长度即渲染长度）</summary>
    public static readonly IReadOnlyList<string> DateFormats =
    [
        "yyyy", "yyyyMM", "yyyyMMdd", "yyyyMMddHH", "yyyyMMddHHmm", "yyyyMMddHHmmss"
    ];

    /// <summary>重置周期</summary>
    public static readonly IReadOnlyList<string> ResetPeriods = ["none", "daily", "monthly", "yearly"];

    /// <summary>字段段大小写模式</summary>
    public static readonly IReadOnlyList<string> SegmentCases = ["keep", "upper", "lower"];

    /// <summary>随机段字符集</summary>
    public static readonly IReadOnlyList<string> SegmentCharsets = ["numeric", "alnum"];

    /// <summary>分段类型（与 docs/contracts/bill-code-segments.json 同源，门禁单测断言相等）</summary>
    public static readonly IReadOnlyList<string> SegmentKinds =
        ["literal", "date", "field", "serial", "random", "uuid"];

    private static readonly Regex FieldNamePattern = GetFieldNamePattern();
    private static readonly Regex FieldValuePattern = GetFieldValuePattern();

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    private readonly IReadOnlyList<BillCodeSegment> _segments;

    private BillCodeTemplate(IReadOnlyList<BillCodeSegment> segments)
    {
        _segments = segments;

        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            switch (segment.Kind)
            {
                case BillCodeSegmentKind.Serial:
                    SerialIndex = i;
                    SerialWidth = segment.Width!.Value;
                    Start = segment.Start!.Value;
                    Step = segment.Step!.Value;
                    SerialReset = segment.Reset ?? "none";
                    MaxSerial = ComputeMaxSerial(SerialWidth);
                    break;
                case BillCodeSegmentKind.Random:
                    HasRandom = true;
                    break;
            }
        }
    }

    /// <summary>规范化分段（空值不输出、顺序固定）</summary>
    public IReadOnlyList<BillCodeSegment> Segments => _segments;

    /// <summary>是否包含流水段</summary>
    public bool HasSerial => SerialIndex >= 0;

    /// <summary>是否包含随机段</summary>
    public bool HasRandom { get; }

    /// <summary>流水位数（无流水段为 0）</summary>
    public int SerialWidth { get; }

    /// <summary>起始值（无流水段为 0）</summary>
    public long Start { get; }

    /// <summary>步长（无流水段为 0）</summary>
    public long Step { get; }

    /// <summary>重置周期（无流水段为 none）</summary>
    public string SerialReset { get; } = "none";

    /// <summary>流水上限（10^width - 1）</summary>
    public long MaxSerial { get; }

    /// <summary>最坏情况渲染长度（用于保存期长度校验与诊断）</summary>
    public int WorstCaseLength => _segments.Sum(segment => segment.Kind switch
    {
        BillCodeSegmentKind.Literal => segment.Value!.Length,
        BillCodeSegmentKind.Date => segment.Format!.Length,
        BillCodeSegmentKind.Field => segment.MaxLength ?? DefaultFieldLength,
        BillCodeSegmentKind.Serial => segment.Width!.Value,
        BillCodeSegmentKind.Random => segment.Length!.Value,
        BillCodeSegmentKind.Uuid => 32,
        _ => 0
    });

    private int SerialIndex { get; } = -1;

    /// <summary>解析并校验存储 JSON（未知键拒绝）</summary>
    public static BillCodeTemplate Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new DomainException("编号模板不能为空");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new DomainException("编号模板不是合法的 JSON");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new DomainException("编号模板必须是分段数组");
            }

            var segments = new List<BillCodeSegment>();
            var index = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                segments.Add(ParseSegment(element, index));
                index++;
            }
            return Build(segments);
        }
    }

    /// <summary>由强类型分段构建（校验不变量 R1–R4）</summary>
    public static BillCodeTemplate Build(IReadOnlyList<BillCodeSegment>? segments)
    {
        if (segments is null || segments.Count == 0)
        {
            throw new DomainException("编号模板至少需要一个分段");
        }
        if (segments.Count > MaxSegments)
        {
            throw new DomainException($"编号模板最多 {MaxSegments} 个分段");
        }

        var normalized = new List<BillCodeSegment>(segments.Count);
        var serialCount = 0;
        var hasDynamic = false;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = Normalize(segments[i], i);
            if (segment.Kind == BillCodeSegmentKind.Serial)
            {
                serialCount++;
            }
            if (segment.Kind != BillCodeSegmentKind.Literal)
            {
                hasDynamic = true;
            }
            normalized.Add(segment);
        }

        if (serialCount > 1)
        {
            throw new DomainException("编号模板最多只能有一个流水段");
        }
        if (!hasDynamic)
        {
            throw new DomainException("编号模板至少需要一个动态分段");
        }

        var template = new BillCodeTemplate(normalized);
        if (template.WorstCaseLength > MaxRenderedLength)
        {
            throw new DomainException($"编号模板最坏长度不能超过 {MaxRenderedLength} 个字符");
        }
        return template;
    }

    /// <summary>唯一性规则约束（R4）</summary>
    public void ValidateUnique(bool unique)
    {
        if (!unique)
        {
            return;
        }
        if (!HasSerial)
        {
            throw new DomainException("唯一规则必须包含流水段");
        }
        if (HasRandom)
        {
            throw new DomainException("唯一规则不能使用随机段");
        }
    }

    /// <summary>规范化 JSON（落库唯一形状）</summary>
    public string ToJson() => JsonSerializer.Serialize(_segments, JsonOptions);

    /// <summary>解析当前周期键；无流水段返回空串</summary>
    public string ResolvePeriod(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        if (!HasSerial || SerialReset == "none")
        {
            return string.Empty;
        }

        var local = TimeZoneInfo.ConvertTime(nowUtc, zone);
        return SerialReset switch
        {
            "daily" => local.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            "monthly" => local.ToString("yyyyMM", CultureInfo.InvariantCulture),
            "yearly" => local.ToString("yyyy", CultureInfo.InvariantCulture),
            _ => string.Empty
        };
    }

    /// <summary>
    /// 渲染编号。<paramref name="allowMissingVariables"/> 为 true 时缺失字段以 <c>[变量]</c> 占位（预览用）。
    /// </summary>
    public string Render(long serial, IReadOnlyDictionary<string, string?>? variables,
        DateTimeOffset nowUtc, TimeZoneInfo zone, bool allowMissingVariables = false,
        ICollection<string>? missingVariables = null)
    {
        if (HasSerial && serial < 1)
        {
            throw new DomainException("流水值必须大于 0");
        }
        if (HasSerial && serial > MaxSerial)
        {
            throw new DomainException($"流水号已达 {SerialWidth} 位上限，请扩展位数或重置流水");
        }

        var local = TimeZoneInfo.ConvertTime(nowUtc, zone);
        var builder = new StringBuilder(WorstCaseLength);
        foreach (var segment in _segments)
        {
            switch (segment.Kind)
            {
                case BillCodeSegmentKind.Literal:
                    builder.Append(segment.Value);
                    break;
                case BillCodeSegmentKind.Date:
                    builder.Append(local.ToString(segment.Format, CultureInfo.InvariantCulture));
                    break;
                case BillCodeSegmentKind.Field:
                    builder.Append(RenderField(segment, variables, allowMissingVariables, missingVariables));
                    break;
                case BillCodeSegmentKind.Serial:
                    builder.Append(serial.ToString(CultureInfo.InvariantCulture).PadLeft(SerialWidth, '0'));
                    break;
                case BillCodeSegmentKind.Random:
                    builder.Append(RenderRandom(segment.Length!.Value, segment.Charset!));
                    break;
                case BillCodeSegmentKind.Uuid:
                    builder.Append(Guid.NewGuid().ToString("N"));
                    break;
            }
        }

        if (builder.Length > MaxRenderedLength)
        {
            throw new DomainException($"编号长度 {builder.Length} 超过 {MaxRenderedLength} 个字符上限");
        }
        return builder.ToString();
    }

    private static BillCodeSegment Normalize(BillCodeSegment segment, int index)
    {
        var kind = segment.Kind;
        if (!SegmentKinds.Contains(kind, StringComparer.Ordinal))
        {
            throw Error(index, $"未知分段类型 {kind}");
        }

        switch (kind)
        {
            case BillCodeSegmentKind.Literal:
                EnsureOnly(index, segment, "value");
                if (string.IsNullOrEmpty(segment.Value))
                {
                    throw Error(index, "literal 段内容不能为空");
                }
                if (segment.Value.Length > MaxLiteralLength)
                {
                    throw Error(index, $"literal 段不能超过 {MaxLiteralLength} 个字符");
                }
                return new BillCodeSegment { Kind = kind, Value = segment.Value };

            case BillCodeSegmentKind.Date:
                EnsureOnly(index, segment, "format");
                if (segment.Format is null || !DateFormats.Contains(segment.Format, StringComparer.Ordinal))
                {
                    throw Error(index, $"日期格式必须是 {string.Join("/", DateFormats)} 之一");
                }
                return new BillCodeSegment { Kind = kind, Format = segment.Format };

            case BillCodeSegmentKind.Field:
                EnsureOnly(index, segment, "variable", "maxLength", "case");
                if (string.IsNullOrWhiteSpace(segment.Variable) || !FieldNamePattern.IsMatch(segment.Variable))
                {
                    throw Error(index, "字段变量名非法：仅允许字母/数字/下划线，且以字母或下划线开头");
                }
                var maxLength = segment.MaxLength ?? DefaultFieldLength;
                if (maxLength is < 1 or > MaxFieldLength)
                {
                    throw Error(index, $"字段最大长度必须在 1–{MaxFieldLength} 之间");
                }
                var caseMode = segment.Case ?? "keep";
                if (!SegmentCases.Contains(caseMode, StringComparer.Ordinal))
                {
                    throw Error(index, $"字段大小写只能是 {string.Join("/", SegmentCases)}");
                }
                return new BillCodeSegment
                {
                    Kind = kind,
                    Variable = segment.Variable,
                    MaxLength = maxLength,
                    Case = caseMode
                };

            case BillCodeSegmentKind.Serial:
                EnsureOnly(index, segment, "width", "start", "step", "reset");
                var width = segment.Width ?? 0;
                if (width is < 1 or > MaxSerialWidth)
                {
                    throw Error(index, $"流水位数必须在 1–{MaxSerialWidth} 之间");
                }
                var start = segment.Start ?? 1;
                if (start < 1)
                {
                    throw Error(index, "流水起始值必须大于 0");
                }
                if (start.ToString(CultureInfo.InvariantCulture).Length > width)
                {
                    throw Error(index, "流水起始值位数不能超过流水位数");
                }
                var step = segment.Step ?? 1;
                if (step < 1)
                {
                    throw Error(index, "流水步长必须大于 0");
                }
                var reset = segment.Reset ?? "none";
                if (!ResetPeriods.Contains(reset, StringComparer.Ordinal))
                {
                    throw Error(index, "流水重置周期只能是 none/daily/monthly/yearly");
                }
                return new BillCodeSegment
                {
                    Kind = kind,
                    Width = width,
                    Start = start,
                    Step = step,
                    Reset = reset
                };

            case BillCodeSegmentKind.Random:
                EnsureOnly(index, segment, "length", "charset");
                var length = segment.Length ?? 0;
                if (length is < MinRandomLength or > MaxRandomLength)
                {
                    throw Error(index, $"随机段长度必须在 {MinRandomLength}–{MaxRandomLength} 之间");
                }
                var charset = segment.Charset ?? "alnum";
                if (!SegmentCharsets.Contains(charset, StringComparer.Ordinal))
                {
                    throw Error(index, $"随机段字符集只能是 {string.Join("/", SegmentCharsets)}");
                }
                return new BillCodeSegment { Kind = kind, Length = length, Charset = charset };

            default: // uuid
                EnsureOnly(index, segment);
                return new BillCodeSegment { Kind = BillCodeSegmentKind.Uuid };
        }
    }

    private static void EnsureOnly(int index, BillCodeSegment segment, params string[] allowed)
    {
        if (segment.Value is not null && !allowed.Contains("value", StringComparer.Ordinal))
        {
            throw Error(index, "value 不属于该分段类型");
        }
        if (segment.Format is not null && !allowed.Contains("format", StringComparer.Ordinal))
        {
            throw Error(index, "format 不属于该分段类型");
        }
        if (segment.Variable is not null && !allowed.Contains("variable", StringComparer.Ordinal))
        {
            throw Error(index, "variable 不属于该分段类型");
        }
        if (segment.MaxLength is not null && !allowed.Contains("maxLength", StringComparer.Ordinal))
        {
            throw Error(index, "maxLength 不属于该分段类型");
        }
        if (segment.Case is not null && !allowed.Contains("case", StringComparer.Ordinal))
        {
            throw Error(index, "case 不属于该分段类型");
        }
        if (segment.Width is not null && !allowed.Contains("width", StringComparer.Ordinal))
        {
            throw Error(index, "width 不属于该分段类型");
        }
        if (segment.Start is not null && !allowed.Contains("start", StringComparer.Ordinal))
        {
            throw Error(index, "start 不属于该分段类型");
        }
        if (segment.Step is not null && !allowed.Contains("step", StringComparer.Ordinal))
        {
            throw Error(index, "step 不属于该分段类型");
        }
        if (segment.Reset is not null && !allowed.Contains("reset", StringComparer.Ordinal))
        {
            throw Error(index, "reset 不属于该分段类型");
        }
        if (segment.Length is not null && !allowed.Contains("length", StringComparer.Ordinal))
        {
            throw Error(index, "length 不属于该分段类型");
        }
        if (segment.Charset is not null && !allowed.Contains("charset", StringComparer.Ordinal))
        {
            throw Error(index, "charset 不属于该分段类型");
        }
    }

    private static BillCodeSegment ParseSegment(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Error(index, "分段必须是 JSON 对象");
        }

        string? kind = null, value = null, format = null, variable = null, caseMode = null, reset = null,
            charset = null;
        int? maxLength = null, width = null, step = null, length = null;
        long? start = null;

        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "kind":
                    kind = ReadString(property.Value, index, "kind");
                    break;
                case "value":
                    value = ReadString(property.Value, index, "value");
                    break;
                case "format":
                    format = ReadString(property.Value, index, "format");
                    break;
                case "variable":
                    variable = ReadString(property.Value, index, "variable");
                    break;
                case "maxLength":
                    maxLength = ReadInt32(property.Value, index, "maxLength");
                    break;
                case "case":
                    caseMode = ReadString(property.Value, index, "case");
                    break;
                case "width":
                    width = ReadInt32(property.Value, index, "width");
                    break;
                case "start":
                    start = ReadInt64(property.Value, index, "start");
                    break;
                case "step":
                    step = ReadInt32(property.Value, index, "step");
                    break;
                case "reset":
                    reset = ReadString(property.Value, index, "reset");
                    break;
                case "length":
                    length = ReadInt32(property.Value, index, "length");
                    break;
                case "charset":
                    charset = ReadString(property.Value, index, "charset");
                    break;
                default:
                    throw Error(index, $"未知字段 {property.Name}");
            }
        }

        return new BillCodeSegment
        {
            Kind = kind ?? string.Empty,
            Value = value,
            Format = format,
            Variable = variable,
            MaxLength = maxLength,
            Case = caseMode,
            Width = width,
            Start = start,
            Step = step,
            Reset = reset,
            Length = length,
            Charset = charset
        };
    }

    private static string? ReadString(JsonElement element, int index, string name)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.String)
        {
            throw Error(index, $"{name} 必须是字符串");
        }
        return element.GetString();
    }

    private static int? ReadInt32(JsonElement element, int index, string name)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var number))
        {
            throw Error(index, $"{name} 必须是整数");
        }
        return number;
    }

    private static long? ReadInt64(JsonElement element, int index, string name)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt64(out var number))
        {
            throw Error(index, $"{name} 必须是整数");
        }
        return number;
    }

    private static string RenderField(BillCodeSegment segment, IReadOnlyDictionary<string, string?>? variables,
        bool allowMissing, ICollection<string>? missing)
    {
        var variable = segment.Variable!;
        if (variables is null || !variables.TryGetValue(variable, out var value) || string.IsNullOrWhiteSpace(value))
        {
            if (!allowMissing)
            {
                throw new DomainException($"编码模板字段段[{variable}]取值缺失");
            }
            missing?.Add(variable);
            return $"[{variable}]";
        }

        if (!FieldValuePattern.IsMatch(value))
        {
            throw new DomainException($"编码模板字段段[{variable}]取值含非法字符：仅允许字母/数字/下划线/短横线");
        }
        var maxLength = segment.MaxLength ?? DefaultFieldLength;
        if (value.Length > maxLength)
        {
            throw new DomainException($"编码模板字段段[{variable}]取值超过 {maxLength} 个字符");
        }

        return segment.Case switch
        {
            "upper" => value.ToUpperInvariant(),
            "lower" => value.ToLowerInvariant(),
            _ => value
        };
    }

    private static string RenderRandom(int length, string charset)
    {
        const string numeric = "0123456789";
        const string alnum = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var pool = charset == "numeric" ? numeric : alnum;
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
        }
        return new string(chars);
    }

    private static long ComputeMaxSerial(int width)
    {
        long max = 0;
        for (var i = 0; i < width; i++)
        {
            max = checked(max * 10 + 9);
        }
        return max;
    }

    private static DomainException Error(int index, string message)
        => new($"模板第 {index + 1} 段：{message}");
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled)]
    private static partial Regex GetFieldNamePattern();
    [GeneratedRegex("^[A-Za-z0-9_-]+$", RegexOptions.Compiled)]
    private static partial Regex GetFieldValuePattern();
}

/// <summary>分段类型常量（与 docs/contracts/bill-code-segments.json 一致）</summary>
public static class BillCodeSegmentKind
{
    public const string Literal = "literal";
    public const string Date = "date";
    public const string Field = "field";
    public const string Serial = "serial";
    public const string Random = "random";
    public const string Uuid = "uuid";
}
