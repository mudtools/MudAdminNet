using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 注释卫生门禁（docs/PRD/后端代码注释整改方案.md）：
/// G-1 工单 / 里程碑 / 章节号；G-2 装饰线；G-3a 连续 // 超过 6 行；G-3b 连续 /// 超过 15 行；
/// G-4 单文件 docs/ 引用超过 2 处；G-5 注释行超过 140 字符。
/// 扫描 framework / modules / hosts / tests / tools，跳过 bin / obj 与本文件；
/// 原始字符串（"""）区间内的整行不计为注释。规则权威只在本类，comment-audit.ps1 只做度量。
/// </summary>
public sealed class CommentHygieneArchitectureTests
{
    private const int LineBlockMax = 6;
    private const int DocBlockMax = 15;
    private const int DocsRefsMax = 2;
    private const int LineMaxLength = 140;

    /// <summary>工单号 / 里程碑号 / 文档章节号</summary>
    private static readonly Regex ForbiddenMarker = new(
        "BUG-\\d+|PRD-\\d+|迭代\\s*[A-Z]|M\\d-\\d+|§\\s*\\d",
        RegexOptions.Compiled);

    /// <summary>装饰线：// —— / // === / // ***</summary>
    private static readonly Regex DecorationLine = new(
        "^//+\\s*[\u2014\u2013=*]{2,}",
        RegexOptions.Compiled);

    [Fact]
    public void 注释不得包含工单号或章节号()
    {
        var offenders = new List<string>();
        foreach (var file in EnumerateSourceFiles())
        {
            for (var index = 0; index < file.Lines.Length; index++)
            {
                if (!file.IsComment[index])
                {
                    continue;
                }

                if (ForbiddenMarker.IsMatch(file.Lines[index]))
                {
                    offenders.Add($"{file.RelativePath}:{index + 1} G-1 {file.Lines[index].Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "注释禁止携带工单号 / 里程碑号 / 文档章节号（历史信息不入代码，需求语义只留文件级指针）：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 注释不得使用装饰线()
    {
        var offenders = new List<string>();
        foreach (var file in EnumerateSourceFiles())
        {
            for (var index = 0; index < file.Lines.Length; index++)
            {
                if (file.IsComment[index] && DecorationLine.IsMatch(file.Lines[index].TrimStart()))
                {
                    offenders.Add($"{file.RelativePath}:{index + 1} G-2 {file.Lines[index].Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "注释禁止装饰线（// —— 、// === 、// ***），装配顺序由代码本身表达：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 连续注释块不得超过上限()
    {
        var offenders = new List<string>();
        foreach (var file in EnumerateSourceFiles())
        {
            var maxSlash = 0;
            var maxDoc = 0;
            var runSlash = 0;
            var runDoc = 0;
            for (var index = 0; index < file.Lines.Length; index++)
            {
                if (!file.IsComment[index])
                {
                    runSlash = 0;
                    runDoc = 0;
                    continue;
                }

                if (file.IsDoc[index])
                {
                    runDoc++;
                    runSlash = 0;
                    if (runDoc > maxDoc) { maxDoc = runDoc; }
                }
                else
                {
                    runSlash++;
                    runDoc = 0;
                    if (runSlash > maxSlash) { maxSlash = runSlash; }
                }
            }

            if (maxSlash > LineBlockMax)
            {
                offenders.Add($"{file.RelativePath} G-3a 连续 // {maxSlash} 行 > {LineBlockMax}");
            }
            if (maxDoc > DocBlockMax)
            {
                offenders.Add($"{file.RelativePath} G-3b 连续 /// {maxDoc} 行 > {DocBlockMax}");
            }
        }

        Assert.True(offenders.Count == 0,
            $"连续行注释 ≤{LineBlockMax} 行、连续文档注释 ≤{DocBlockMax} 行，超出说明注释在替文档说话：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 单文件文档指针不得超过两处()
    {
        var offenders = new List<string>();
        foreach (var file in EnumerateSourceFiles())
        {
            var refs = 0;
            for (var index = 0; index < file.Lines.Length; index++)
            {
                if (file.IsComment[index] && file.Lines[index].Contains("docs/", StringComparison.Ordinal))
                {
                    refs++;
                }
            }

            if (refs > DocsRefsMax)
            {
                offenders.Add($"{file.RelativePath} G-4 docs/ 引用 {refs} 处 > {DocsRefsMax}");
            }
        }

        Assert.True(offenders.Count == 0,
            $"每文件 docs/ 引用 ≤{DocsRefsMax} 处，且只应出现在文件头或类型级 summary：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 注释行不得超过140字符()
    {
        var offenders = new List<string>();
        foreach (var file in EnumerateSourceFiles())
        {
            for (var index = 0; index < file.Lines.Length; index++)
            {
                if (file.IsComment[index] && file.Lines[index].Length > LineMaxLength)
                {
                    offenders.Add($"{file.RelativePath}:{index + 1} G-5 {file.Lines[index].Length} 字符");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            $"注释行 ≤{LineMaxLength} 字符（含缩进），超长请拆分或改为短指针：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 扫描必须命中真实源码树()
    {
        var files = EnumerateSourceFiles().ToList();
        Assert.True(files.Count > 1000, $"扫描文件数异常（{files.Count}），禁止「扫不到文件 = 通过」。");
    }

    [Fact]
    public void 禁用标记判据应命中典型样本且不误伤()
    {
        Assert.Matches(ForbiddenMarker, "// 修复 BUG-12：空页按失败计");
        Assert.Matches(ForbiddenMarker, "/// 语义见 docs/需求说明-06-AI知识库.md §4.1");
        Assert.Matches(ForbiddenMarker, "// 迭代 F 补充表格行粒度（PRD-25）");
        Assert.DoesNotMatch(ForbiddenMarker, "// 分片间隔 4 秒，预算耗尽即止损");
        Assert.DoesNotMatch(ForbiddenMarker, "/// <summary>对应源项目标签</summary>");
    }

    [Fact]
    public void 装饰线判据应命中且不误伤编号步骤()
    {
        Assert.Matches(DecorationLine, "// —— 配置装配 ——");
        Assert.Matches(DecorationLine, "// ===== 内部实现 =====");
        Assert.DoesNotMatch(DecorationLine, "// 1) 校验码：开关打开但参数非法");
    }

    [Fact]
    public void 原始字符串内的斜杠行不得计为注释()
    {
        var lines = new[]
        {
            "var text = \"\"\"",
            "// 这行是示例文本，不是注释",
            "\"\"\";",
            "// 这才是注释"
        };
        var (isComment, _) = ClassifyLines(lines);
        Assert.False(isComment[1]);
        Assert.True(isComment[3]);

        // 单行原始字符串（同行开 + 闭）之后的状态必须复位，否则其后的真实注释会被当成字符串内容漏检
        var inline = new[] { "const string json = \"\"\"[]\"\"\";", "// 同行闭合后仍是注释" };
        var (inlineComment, _) = ClassifyLines(inline);
        Assert.True(inlineComment[1]);
    }

    [Fact]
    public void 连续块边界应按阈值判定()
    {
        Assert.True(CountRun(MakeComments(LineBlockMax, false), false) <= LineBlockMax);
        Assert.True(CountRun(MakeComments(LineBlockMax + 1, false), false) > LineBlockMax);
        Assert.True(CountRun(MakeComments(DocBlockMax, true), true) <= DocBlockMax);
        Assert.True(CountRun(MakeComments(DocBlockMax + 1, true), true) > DocBlockMax);
    }

    private static string[] MakeComments(int count, bool doc)
        => Enumerable.Range(0, count)
            .Select(_ => doc ? "/// 文档注释" : "// 行注释")
            .ToArray();

    private static int CountRun(string[] lines, bool doc)
    {
        var (_, isDoc) = ClassifyLines(lines);
        var max = 0;
        var run = 0;
        for (var index = 0; index < lines.Length; index++)
        {
            if (isDoc[index] == doc && lines[index].TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                run++;
                if (run > max) { max = run; }
            }
            else
            {
                run = 0;
            }
        }
        return max;
    }

    private static (bool[] IsComment, bool[] IsDoc) ClassifyLines(string[] lines)
    {
        var isComment = new bool[lines.Length];
        var isDoc = new bool[lines.Length];
        var inRawString = false;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];

            var trimmed = line.TrimStart();

            // 原始字符串（"""）可能从代码行中段开始；按本行分隔符出现次数的奇偶翻转状态，
            // 同行的「开 + 闭」净变化为零。注释文本里的三连引号不参与状态机。
            var delimiterCount = CountTripleQuotes(line);
            if (inRawString)
            {
                if (delimiterCount % 2 == 1)
                {
                    inRawString = false;
                }

                continue;
            }

            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                isComment[index] = true;
                isDoc[index] = trimmed.StartsWith("///", StringComparison.Ordinal);
                continue;
            }

            if (delimiterCount % 2 == 1)
            {
                inRawString = true;
            }
        }

        return (isComment, isDoc);
    }

    /// <summary>统计一行内三连引号分隔符出现次数（不重叠匹配，与编译器取最长分隔符的差异不影响奇偶判定）</summary>
    private static int CountTripleQuotes(string line)
    {
        var count = 0;
        var position = line.IndexOf("\"\"\"", StringComparison.Ordinal);
        while (position >= 0)
        {
            count++;
            position = line.IndexOf("\"\"\"", position + 3, StringComparison.Ordinal);
        }

        return count;
    }

    private static IEnumerable<SourceFile> EnumerateSourceFiles()
    {
        var root = LocateBackendRoot();
        string[] directories =
        [
            "framework",
            "modules",
            "hosts",
            "tests",
            "tools"
        ];

        var files = new List<SourceFile>();
        foreach (var directory in directories)
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildOutput(file) || IsSelf(file))
                {
                    continue;
                }

                files.Add(ReadFile(root, file));
            }
        }

        return files;
    }

    private static SourceFile ReadFile(string root, string file)
    {
        var lines = File.ReadAllLines(file);
        var (isComment, isDoc) = ClassifyLines(lines);
        return new SourceFile(Path.GetRelativePath(root, file).Replace('\\', '/'), lines, isComment, isDoc);
    }

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSelf(string file)
        => string.Equals(Path.GetFileName(file), "CommentHygieneArchitectureTests.cs", StringComparison.Ordinal);

    /// <summary>bin/Debug/net10.0/ 向上定位 backend/（与 DependencyTests / DateTimeArchitectureTests 一致）</summary>
    private static string LocateBackendRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return Path.Combine(directory.FullName, "backend");
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位 backend/（MudAdmin.slnx）");
    }

    private sealed record SourceFile(string RelativePath, string[] Lines, bool[] IsComment, bool[] IsDoc);
}
