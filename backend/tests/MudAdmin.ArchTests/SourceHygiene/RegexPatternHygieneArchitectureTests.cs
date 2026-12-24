using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 正则源码卫生门禁：生产代码静态正则字面量不得重复出现，
/// 跨模块契约统一由 SharedKernel/Utils/ValidationPatterns.cs 维护，组件局部模式由内部辅助类聚合。
/// </summary>
public sealed class RegexPatternHygieneArchitectureTests
{
    private static readonly Regex Declaration = new(
        @"(?:\[GeneratedRegex\(|\bnew\s+Regex\()\s*(?<lit>@""(?:[^""]|"""")*""|""(?:\\.|[^""\\])*"")",
        RegexOptions.Compiled);

    /// <summary>字面相同但契约不同的合法重复：字典类型编码与 AI 元数据变量名</summary>
    private static readonly string[] AllowedDuplicates = [@"^[a-z][a-z0-9_]*$"];

    private static readonly string[] Roots = ["framework", "modules", "hosts"];

    [Fact]
    public void 静态正则提取应归一逐字与转义字面量()
    {
        var verbatim = Normalize(Declaration.Match("[GeneratedRegex(@\"^\\d+$\")]").Groups["lit"].Value);
        var escaped = Normalize(Declaration.Match("new Regex(\"^\\\\d+$\")").Groups["lit"].Value);

        Assert.Equal(@"^\d+$", verbatim);
        Assert.Equal(verbatim, escaped);
    }

    [Fact]
    public void 业务代码静态正则字面量不得新增重复()
    {
        var occurrences = new List<(string Pattern, string Location)>();
        foreach (var source in Roots
            .SelectMany(root => ArchScan.Snapshots(Path.Combine(ArchScan.BackendRoot, root))))
        {
            var text = string.Join("\n", source.Lines);
            foreach (Match match in Declaration.Matches(text))
            {
                var line = 1;
                for (var index = 0; index < match.Index; index++)
                {
                    if (text[index] == '\n')
                    {
                        line++;
                    }
                }
                occurrences.Add((Normalize(match.Groups["lit"].Value),
                    $"{Path.GetRelativePath(ArchScan.BackendRoot, source.Path)}:{line}"));
            }
        }

        Assert.True(occurrences.Count > 80, $"正则声明仅 {occurrences.Count} 处，扫描范围异常");

        var duplicates = occurrences
            .GroupBy(item => item.Pattern, StringComparer.Ordinal)
            .Where(group => group.Count() > 1 && !AllowedDuplicates.Contains(group.Key, StringComparer.Ordinal))
            .Select(group => $"{group.Key} -> {string.Join(", ", group.Select(item => item.Location))}")
            .ToList();

        Assert.True(duplicates.Count == 0,
            "跨模块契约请复用 ValidationPatterns，同程序集局部模式请聚合到内部辅助类，违规重复：\n  "
            + string.Join("\n  ", duplicates));
    }

    private static string Normalize(string literal)
    {
        if (literal.StartsWith("@\"", StringComparison.Ordinal))
        {
            return literal[2..^1].Replace("\"\"", "\"");
        }
        var raw = literal[1..^1];
        var result = new StringBuilder(raw.Length);
        for (var index = 0; index < raw.Length; index++)
        {
            if (raw[index] == '\\' && index + 1 < raw.Length)
            {
                index++;
                result.Append(raw[index] switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '"' => '"',
                    '\\' => '\\',
                    _ => raw[index]
                });
            }
            else
            {
                result.Append(raw[index]);
            }
        }
        return result.ToString();
    }
}
