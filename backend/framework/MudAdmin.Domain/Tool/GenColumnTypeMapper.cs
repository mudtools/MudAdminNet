using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.Domain.Tool;

/// <summary>
/// 数据库列类型 → C# 类型/控件/查询方式映射（源 GenUtils 的 .NET 移植，属代码生成的领域规则）。
/// 源端产出 Java 类型，这里改为 C# 类型；控件默认值按列名后缀约定推导，生成后可在配置页逐列覆盖。
/// </summary>
public static partial class GenColumnTypeMapper
{
    /// <summary>主键/整型类型名</summary>
    public const string TypeOfLong = "long?";

    /// <summary>字符串类型名</summary>
    public const string TypeOfString = "string";

    /// <summary>时间类型名</summary>
    public const string TypeOfDateTime = "DateTime?";

    /// <summary>
    /// 映射列（未识别类型回退 string）。
    /// 返回命名元组而非独立类型：领域装配只需三元结果，避免引入额外的"伪实体"参与映射门禁。
    /// </summary>
    public static (string CsType, string HtmlType, string QueryType) Map(string? columnName, string? dbType)
    {
        // 同时兼容「数据库类型」（bigint/varchar(64)）与「FreeSql CsType」（long/string/DateTime）
        var csType = NormalizeDbType(dbType) switch
        {
            "long" or "int64" or "bigint" or "int8" or "integer" or "int" or "int4" or "serial" or "bigserial" =>
                TypeOfLong,
            "int32" or "int16" or "smallint" or "tinyint" or "int2" or "mediumint" or "bit" => "int?",
            "decimal" or "numeric" or "number" or "money" or "smallmoney" => "decimal?",
            "float" or "double" or "real" or "float8" or "float4" or "binary_double" => "double?",
            "datetime" or "timestamp" or "timestamptz" or "date" or "time" or "datetime2" or "smalldatetime" =>
                TypeOfDateTime,
            "bool" or "boolean" or "Boolean" => "bool?",
            _ => TypeOfString
        };

        return (csType, ResolveHtmlType(columnName, csType), ResolveQueryType(columnName, csType));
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

    /// <summary>控件类型：列名后缀约定优先，其次按 C# 类型</summary>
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

        return csType == TypeOfDateTime ? "datetime" : "input";
    }

    /// <summary>查询方式：时间字段区间，名称/编码类模糊，其余等值</summary>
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

    /// <summary>取类型前缀（varchar(64) → varchar、decimal(10,2) → decimal）</summary>
    [GeneratedRegex(@"^([a-z_]+)")]
    private static partial Regex TypePrefixRegex();
}
