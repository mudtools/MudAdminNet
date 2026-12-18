using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 标识符命名门禁（CA1707 整改，2026-11）：常量（<c>const</c> / <c>static readonly</c>）与枚举成员统一 PascalCase，
/// 不得沿用 Java 源端的 SCREAMING_SNAKE 风格。
/// 编译器 CA1707 只覆盖"含下划线"的名字，全大写的单词型标识符（如 <c>public const string CANCEL</c>）不会报警，
/// 故由本守卫扫描源码兜底，避免回退到两种风格混排。
/// </summary>
public class IdentifierNamingArchitectureTests
{
    /// <summary>与编译器判定口径一致：声明片段中紧邻 <c>=</c> / <c>;</c> / <c>{</c> 之前的标识符即被声明名。</summary>
    private static readonly Regex ConstantDeclaration = new(
        @"\bconst\s+[^\r\n=;{]{1,120}?([A-Za-z_]\w*)\s*(?:=|;|\{)",
        RegexOptions.Compiled);

    private static readonly Regex StaticReadonlyDeclaration = new(
        @"\bstatic\s+readonly\s+[^\r\n=;{]{1,120}?([A-Za-z_]\w*)\s*(?:=|;|\{)",
        RegexOptions.Compiled);

    private static readonly Regex EnumStart = new(@"\benum\s+[A-Za-z_]\w*", RegexOptions.Compiled);

    private static readonly Regex EnumMember = new(
        @"^\s*([A-Za-z_]\w*)\s*(?:=[^,]*?)?,?\s*(?://.*)?$",
        RegexOptions.Compiled);

    [Fact]
    public void 常量判据应命中违规样本且放行合规写法()
    {
        Assert.Matches(ConstantDeclaration, "public const string MAX_RETRY_COUNT = 3;");
        Assert.Matches(ConstantDeclaration, "public const string MaxRetryCount = 3;");
        Assert.DoesNotMatch(ConstantDeclaration, "private int maxRetryCount = 3;");

        Assert.True(IsConstantViolation("MAX_RETRY_COUNT"));
        Assert.True(IsConstantViolation("CANCEL"));
        Assert.False(IsConstantViolation("MaxRetryCount"));
    }

    [Fact]
    public void 静态只读字段判据应区分私有驼峰与喊叫式()
    {
        Assert.True(IsStaticReadonlyViolation("HTTP_TIMEOUT"));
        Assert.False(IsStaticReadonlyViolation("_maxRetryCount"));
        Assert.False(IsStaticReadonlyViolation("DefaultTimeout"));
    }

    [Fact]
    public void 枚举成员判据应命中喊叫式成员()
    {
        const string sample = """
            public enum JobStatus
            {
                RUNNING = 1,
                Pending,
            }
            """;
        var (members, _) = ExtractEnumMembers(sample.Split('\n'));
        Assert.Equal(["RUNNING"], members.Values.Where(IsMemberViolation).ToList());
        Assert.Equal(["RUNNING", "Pending"], members.Values.ToList());
    }

    [Fact]
    public void 常量与枚举成员应使用PascalCase()
    {
        var offenders = new List<string>();
        var scanned = 0;

        foreach (var directory in SourceDirectories())
        {
            foreach (var source in ArchScan.Snapshots(directory))
            {
                scanned++;
                ScanFile(source, offenders);
            }
        }

        Assert.True(scanned > 300, $"扫描文件数异常（{scanned}），禁止「扫不到文件 = 通过」。");
        Assert.True(offenders.Count == 0,
            "常量与枚举成员必须使用 PascalCase（禁止 SCREAMING_SNAKE），违规清单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    private static IEnumerable<string> SourceDirectories()
    {
        yield return Path.Combine(ArchScan.BackendRoot, "framework");
        yield return Path.Combine(ArchScan.BackendRoot, "modules");
        foreach (var host in ArchScan.ExecutionHosts)
        {
            yield return ArchScan.HostRoot(host);
        }
    }

    private static void ScanFile(SourceText source, List<string> offenders)
    {
        var relative = Path.GetRelativePath(ArchScan.BackendRoot, source.Path);
        var (enumMembers, enumRanges) = ExtractEnumMembers(source.Lines);
        var memberLines = enumRanges.ToHashSet();

        for (var index = 0; index < source.Lines.Length; index++)
        {
            var line = source.Lines[index];
            var trimmed = line.TrimStart();

            if (memberLines.Contains(index))
            {
                if (enumMembers.TryGetValue(index, out var name) && IsMemberViolation(name))
                {
                    offenders.Add($"{relative}:{index + 1} → 枚举成员 {name}");
                }

                continue;
            }

            if (IsComment(trimmed))
            {
                continue;
            }

            var constant = ConstantDeclaration.Match(line);
            if (constant.Success && IsConstantViolation(constant.Groups[1].Value))
            {
                offenders.Add($"{relative}:{index + 1} → 常量 {constant.Groups[1].Value}");
            }

            var staticReadonly = StaticReadonlyDeclaration.Match(line);
            if (staticReadonly.Success && IsStaticReadonlyViolation(staticReadonly.Groups[1].Value))
            {
                offenders.Add($"{relative}:{index + 1} → 静态只读字段 {staticReadonly.Groups[1].Value}");
            }
        }
    }

    /// <summary>定位枚举体（enum 关键字到闭合花括号），返回成员名按行与成员行号集合；花括号计数只对非注释行生效。</summary>
    private static (Dictionary<int, string> Members, HashSet<int> MemberLines) ExtractEnumMembers(string[] lines)
    {
        var members = new Dictionary<int, string>();
        var memberLines = new HashSet<int>();
        var depth = 0;
        var pending = false;

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var trimmed = line.TrimStart();

            if (depth > 0)
            {
                depth += IsComment(trimmed) ? 0 : CountBraceDelta(line);
                if (depth <= 0)
                {
                    depth = 0;
                    continue;
                }

                if (IsComment(trimmed) || trimmed.StartsWith('['))
                {
                    continue;
                }

                var member = EnumMember.Match(line);
                if (member.Success)
                {
                    members[index] = member.Groups[1].Value;
                    memberLines.Add(index);
                }

                continue;
            }

            if (pending)
            {
                var pendingDelta = IsComment(trimmed) ? 0 : CountBraceDelta(line);
                if (pendingDelta > 0)
                {
                    pending = false;
                    depth = pendingDelta;
                }

                continue;
            }

            if (!EnumStart.IsMatch(line) || IsComment(trimmed))
            {
                continue;
            }

            var startDelta = CountBraceDelta(line);
            if (startDelta > 0)
            {
                depth = startDelta;
            }
            else if (!line.Contains('{', StringComparison.Ordinal))
            {
                pending = true;
            }
        }

        return (members, memberLines);
    }

    private static int CountBraceDelta(string line)
        => line.Count(c => c == '{') - line.Count(c => c == '}');

    private static bool IsConstantViolation(string name)
        => name.Contains('_', StringComparison.Ordinal) || IsShouty(name);

    private static bool IsMemberViolation(string name)
        => IsConstantViolation(name);

    /// <summary><c>static readonly</c> 私有字段允许 <c>_camelCase</c>（.editorconfig 的 private_fields 风格），其余按常量口径。</summary>
    private static bool IsStaticReadonlyViolation(string name)
        => IsShouty(name) || (name.Contains('_', StringComparison.Ordinal) && !IsPrivateFieldStyle(name));

    private static bool IsPrivateFieldStyle(string name)
        => name.Length > 1 && name[0] == '_' && char.IsLower(name[1]);

    /// <summary>全大写（可含数字）的"喊叫式"命名，如 <c>CANCEL</c> / <c>HTTP</c>。</summary>
    private static bool IsShouty(string name)
        => name.Length > 1 && name.All(c => char.IsUpper(c) || char.IsDigit(c));

    private static bool IsComment(string trimmed)
        => trimmed is ['/', '/', ..]
            || trimmed.StartsWith('*')
            || trimmed.StartsWith("/*", StringComparison.Ordinal);
}
