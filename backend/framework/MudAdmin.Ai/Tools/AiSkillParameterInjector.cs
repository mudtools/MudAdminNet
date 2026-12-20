using System.Text.RegularExpressions;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 技能正文参数化占位符替换（纯函数，可测）：语法仅 <c>{{var}}</c>，
/// <c>var</c> 必须命中元数据 <c>variables</c> 白名单且取值非空才会替换；其余占位符原样保留并回传清单。
/// 不支持条件 / 循环 / 表达式 / 资源引用内联——资源一律走 skill_read_resource 工具读取。
/// </summary>
public static class AiSkillParameterInjector
{
    /// <summary>登录态用户昵称变量名。</summary>
    public const string UserNameVariable = "user_name";

    /// <summary>登录态部门名变量名。</summary>
    public const string DeptNameVariable = "dept_name";

    /// <summary>当前日期变量名（YYYY-MM-DD，取自 TimeProvider）。</summary>
    public const string CurrentDateVariable = "current_date";

    private static readonly Regex PlaceholderPattern = new(@"\{\{([^{}]+?)\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// 执行替换：返回替换后内容与未解析的变量名（去重、保持出现顺序）。
    /// </summary>
    public static (string Content, IReadOnlyList<string> Unresolved) Replace(string content,
        IReadOnlyList<string>? whitelist, IReadOnlyDictionary<string, string>? values)
    {
        if (string.IsNullOrEmpty(content))
        {
            return (content ?? string.Empty, []);
        }

        // 白名单大小写不敏感；命中后回落到白名单中的规范拼写再查取值，避免同一变量因大小写差异漏替换
        var allowed = whitelist is null
            ? null
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (whitelist is not null)
        {
            foreach (var name in whitelist)
            {
                allowed!.TryAdd(name, name);
            }
        }

        var resolved = values is null
            ? null
            : new Dictionary<string, string>(values, StringComparer.Ordinal);
        var unresolved = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var result = PlaceholderPattern.Replace(content, match =>
        {
            var name = match.Groups[1].Value.Trim();
            var lookup = name.Length > 0 && allowed is not null && allowed.TryGetValue(name, out var mapped)
                ? mapped
                : name;
            if (lookup.Length == 0
                || allowed is not null && !allowed.ContainsKey(lookup)
                || resolved is null || !resolved.TryGetValue(lookup, out var value) || string.IsNullOrEmpty(value))
            {
                if (seen.Add(name))
                {
                    unresolved.Add(name);
                }
                return match.Value;
            }

            return value;
        });

        return (result, unresolved);
    }
}
