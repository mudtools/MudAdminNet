using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace MudAdmin.SharedKernel.Log;

/// <summary>
/// 敏感字段集中脱敏（纯 BCL，正则实现，不引入 JSON DOM）：
/// 操作日志的请求/响应体在落库前统一经过本类，避免"逐控制器手工排除"漏字段。
/// 覆盖三种载体：JSON 字符串值、JSON 对象/数组值、表单/查询串（key=value）。
/// 键名大小写不敏感；替换后保留原键名，只把值改为 ******。
/// </summary>
public static class SensitiveFieldMasker
{
    /// <summary>默认敏感字段（与 <c>Logs:OperLog:SensitiveFields</c> 取并集）</summary>
    public static readonly IReadOnlyList<string> DefaultFields =
    [
        "password", "oldPassword", "newPassword", "confirmPassword",
        "token", "accessToken", "refreshToken",
        "secret", "apiKey", "authorization", "cookie",
        "idCard", "bankCard"
    ];

    private const string MaskedValue = "\"******\"";

    private static readonly ConcurrentDictionary<string, Regex[]> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 脱敏文本中的敏感字段值；空文本原样返回。
    /// </summary>
    /// <param name="text">请求体/响应体/查询串原文</param>
    /// <param name="extraFields">追加字段（配置注入）</param>
    public static string? Mask(string? text, IEnumerable<string>? extraFields = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        foreach (var field in CollectFields(extraFields))
        {
            if (!text.Contains(field, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var regexes = Cache.GetOrAdd(field, static name => BuildRegexes(name));

            // JSON：字符串值、对象/数组值、数字/布尔/null 标量
            text = regexes[0].Replace(text, static m => m.Groups[1].Value + MaskedValue);
            text = regexes[1].Replace(text, static m => m.Groups[1].Value + MaskedValue);
            text = regexes[3].Replace(text, static m => m.Groups[1].Value + MaskedValue);

            // 表单 / 查询串：key=value
            text = regexes[2].Replace(text, static m => m.Groups[1].Value + m.Groups[2].Value + "******");
        }

        return text;
    }

    /// <summary>默认清单与追加清单的并集（去重、忽略大小写、剔除非法字段名）</summary>
    private static IEnumerable<string> CollectFields(IEnumerable<string>? extraFields)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in DefaultFields.Concat(extraFields ?? []))
        {
            if (string.IsNullOrWhiteSpace(field) || !IsValidFieldName(field))
            {
                continue;
            }

            if (seen.Add(field))
            {
                yield return field;
            }
        }
    }

    /// <summary>字段名只允许字母/数字/下划线/短横线，防止配置注入破坏正则</summary>
    private static bool IsValidFieldName(string field)
        => field.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    private static Regex[] BuildRegexes(string field)
    {
        var escaped = Regex.Escape(field);
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;

        return
        [
            // "key":"value"（含转义引号）
            new Regex($"(\"{escaped}\"\\s*:\\s*)\"(?:[^\"\\\\]|\\\\.)*\"", options),
            // "key":{...} / "key":[...]（单层，嵌套由内层字段各自命中）
            new Regex($"(\"{escaped}\"\\s*:\\s*)(?:\\{{[^{{}}]*\\}}|\\[[^\\[\\]]*\\])", options),
            // key=value（表单/查询串）
            new Regex($"(^|[?&;])({escaped}=)([^&;\\s]*)", options),
            // "key":null|true|false|数字（无引号标量值，避免数字/布尔/null 型敏感值漏脱敏）
            new Regex($"(\"{escaped}\"\\s*:\\s*)(?:null|true|false|-?\\d+(?:\\.\\d+)?(?:[eE][+-]?\\d+)?)", options),
        ];
    }
}
