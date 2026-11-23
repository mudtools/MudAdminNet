using System.Text;

namespace MudAdmin.SharedKernel.Excel;

/// <summary>
/// 工作表名净化：Excel 禁止 <c>\ / ? * [ ] :</c>（NPOI 遇到直接抛异常），
/// 名称长度上限 31 字符，空名回退 <c>Sheet1</c>。
/// </summary>
public static class ExcelSheetNames
{
    /// <summary>工作表名最大长度（Excel 硬限制）</summary>
    public const int MaxLength = 31;

    private static readonly char[] Forbidden = ['\\', '/', '?', '*', '[', ']', ':'];

    /// <summary>净化工作表名；返回可直接传给 NPOI 的合法名称</summary>
    public static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Sheet1";
        }

        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (Array.IndexOf(Forbidden, ch) >= 0 || char.IsControl(ch))
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(ch);
            }
        }

        var sanitized = builder.ToString().Trim();
        if (sanitized.Length == 0)
        {
            return "Sheet1";
        }

        return sanitized.Length > MaxLength ? sanitized[..MaxLength] : sanitized;
    }
}
