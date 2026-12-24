using System.Text.RegularExpressions;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 只读 SQL 语法门（FR-D.2）：SELECT/WITH 起始、禁止多语句与注释夹带写操作、禁止 SELECT ... INTO、
/// 禁止常见文件/存储过程/扩展过程入口。只做词法白名单，不替代数据库账号权限——两条防线同时生效。
/// </summary>
internal static partial class AiSqlGuard
{
    /// <summary>写操作与危险入口关键词（词边界匹配，已剔除字符串、标识符与注释）。</summary>
    private static readonly Regex DangerousKeyword = GetDangerousKeyword();

    private static readonly Regex FirstKeyword = GetFirstKeyword();

    /// <summary>注释、字符串字面量与各类标识符引号：整体剔除，避免关键字藏在其中绕过词法检查。</summary>
    private static readonly Regex CommentOrQuoted = GetCommentOrQuoted();

    /// <summary>校验 SQL 为单条只读查询；违例抛 <see cref="DomainException"/>。</summary>
    public static void EnsureReadOnly(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new DomainException("SQL 不能为空");
        }

        var text = sql.Trim();
        // 允许恰好一个结尾分号；分号出现在中间即视为多语句（含存储过程体/批量注入）
        if (text.EndsWith(';'))
        {
            text = text[..^1].TrimEnd();
        }
        if (text.Contains(';'))
        {
            throw new DomainException("仅允许单条 SQL 语句，禁止多语句执行");
        }

        var stripped = CommentOrQuoted.Replace(text, string.Empty);
        var match = FirstKeyword.Match(stripped);
        if (!match.Success
            || !(string.Equals(match.Groups[1].Value, "select", StringComparison.OrdinalIgnoreCase)
                || string.Equals(match.Groups[1].Value, "with", StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainException("仅允许 SELECT 查询（CTE 以 WITH 开头）");
        }

        var dangerous = DangerousKeyword.Match(stripped);
        if (dangerous.Success)
        {
            throw new DomainException($"SQL 含非只读关键字：{dangerous.Groups[0].Value}");
        }
    }

    [GeneratedRegex(@"\b(insert|update|delete|drop|alter|create|truncate|merge|grant|revoke|deny|execute|exec|call|copy|into|load_file|backup|restore|shutdown|kill)\b|\b(xp_|sp_)[a-z0-9_]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GetDangerousKeyword();
    [GeneratedRegex(@"^\s*([A-Za-z]+)", RegexOptions.CultureInvariant)]
    private static partial Regex GetFirstKeyword();
    [GeneratedRegex("(?s)/\\*.*?\\*/|--[^\\r\\n]*|'(?:[^']|'')*'|\"(?:[^\"]|\"\")*\"|`(?:[^`]|``)*`|\\[(?:[^\\]]|\\]\\])*\\]", RegexOptions.CultureInvariant)]
    private static partial Regex GetCommentOrQuoted();
}
