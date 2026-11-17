using System.Text;
using System.Text.RegularExpressions;

namespace RuoYi.Application.Tool;

/// <summary>列类型映射结果（对应源 GenUtils.initColumnField 的产物）</summary>
/// <param name="CsType">C# 类型名（long/string/DateTime/decimal?…）</param>
/// <param name="HtmlType">前端控件类型（input/textarea/select/radio/datetime/imageUpload…）</param>
/// <param name="QueryType">查询方式（EQ/NE/GT/LT/LIKE/BETWEEN）</param>
public sealed record GenColumnMapping(string CsType, string HtmlType, string QueryType);

/// <summary>
/// 数据库列类型 → C# 类型/控件/查询方式映射（源 GenUtils 的 .NET 移植）。
/// 说明：源端产出 Java 类型，这里改为 C# 类型（long?/int?/string/DateTime?/decimal?…），
/// 并按列名后缀约定（_time/_date/_at → datetime，_status → radio，_type → select）给出默认控件，
/// 生成后仍可在「生成配置」页逐列覆盖。
/// </summary>
public static partial class GenColumnTypeMapper
{
    /// <summary>主键无符号大整数（雪花 ID）类型名</summary>
    public const string TypeOfLong = "long?";

    /// <summary>字符串类型名</summary>
    public const string TypeOfString = "string";

    /// <summary>时间类型名</summary>
    public const string TypeOfDateTime = "DateTime?";

    /// <summary>映射列（ordinal 不敏感；未识别类型回退 string）</summary>
    public static GenColumnMapping Map(string? columnName, string? dbType)
    {
        var normalized = NormalizeDbType(dbType);
        var csType = normalized switch
        {
            "bigint" or "int8" or "integer" or "int" or "int4" or "serial" or "bigserial" => TypeOfLong,
            "smallint" or "tinyint" or "int2" or "mediumint" or "bit" => "int?",
            "decimal" or "numeric" or "number" or "money" or "smallmoney" => "decimal?",
            "float" or "double" or "real" or "float8" or "float4" or "binary_double" => "double?",
            "datetime" or "timestamp" or "timestamptz" or "date" or "time" or "datetime2" or "smalldatetime" =>
                TypeOfDateTime,
            "bool" or "boolean" => "bool?",
            "blob" or "clob" or "text" or "longtext" or "mediumtext" or "tinytext" or "varbinary" or "binary"
                or "bytea" or "image" or "json" or "jsonb" => TypeOfString,
            _ => TypeOfString
        };

        return new GenColumnMapping(csType, ResolveHtmlType(columnName, csType),
            ResolveQueryType(columnName, csType));
    }

    /// <summary>数据库类型归一（去掉长度/精度与 unsigned 等修饰）</summary>
    public static string NormalizeDbType(string? dbType)
    {
        if (string.IsNullOrWhiteSpace(dbType))
        {
            return string.Empty;
        }

        var match = TypePrefixRegex().Match(dbType.Trim().ToLowerInvariant());
        return match.Success ? match.Groups[1].Value : dbType.Trim().ToLowerInvariant();
    }

    /// <summary>列名 → C# 属性名（snake_case → PascalCase；源 GenUtils.convertClassName）</summary>
    public static string ToPascalCase(string? columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName))
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var part in columnName.Split('_', StringSplitOptions.RemoveEmptyEntries))
        {
            builder.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1)
            {
                builder.Append(part.AsSpan(1));
            }
        }
        return builder.ToString();
    }

    /// <summary>控件类型：名称后缀约定优先，其次按 C# 类型</summary>
    private static string ResolveHtmlType(string? columnName, string csType)
    {
        var name = columnName?.ToLowerInvariant() ?? string.Empty;
        if (name == "status" || name.EndsWith("_status", StringComparison.Ordinal))
        {
            return "radio";
        }
        if (name == "type" || name.EndsWith("_type", StringComparison.Ordinal)
            || name.EndsWith("_category", StringComparison.Ordinal))
        {
            return "select";
        }
        if (name.Contains("image") || name.Contains("avatar") || name.EndsWith("_url", StringComparison.Ordinal))
        {
            return "imageUpload";
        }
        if (name.EndsWith("_time", StringComparison.Ordinal) || name.EndsWith("_date", StringComparison.Ordinal)
            || name.EndsWith("_at", StringComparison.Ordinal))
        {
            return "datetime";
        }

        return csType switch
        {
            TypeOfDateTime => "datetime",
            TypeOfString => "input",
            _ => "input"
        };
    }

    /// <summary>查询方式：名称类字段模糊查询，时间字段区间，其余等值</summary>
    private static string ResolveQueryType(string? columnName, string csType)
    {
        var name = columnName?.ToLowerInvariant() ?? string.Empty;
        if (name.EndsWith("_time", StringComparison.Ordinal) || name.EndsWith("_date", StringComparison.Ordinal)
            || name.EndsWith("_at", StringComparison.Ordinal))
        {
            return "BETWEEN";
        }
        if (csType == TypeOfString && (name.Contains("name") || name.Contains("title")
                                       || name.Contains("code") || name.Contains("key")))
        {
            return "LIKE";
        }
        return "EQ";
    }

    /// <summary>取类型前缀（如 varchar(64) → varchar、decimal(10,2) → decimal）</summary>
    [GeneratedRegex(@"^([a-z_]+)")]
    private static partial Regex TypePrefixRegex();
}
