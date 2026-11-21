using System.Text.RegularExpressions;

namespace RuoYi.ArchTests;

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
    public void 常量与枚举成员应使用PascalCase()
    {
        var root = LocateBackendRoot();
        var offenders = new List<string>();

        foreach (var projectRoot in new[] { "src", "modules", "workers", "gateways", "hosts" })
        {
            var directory = Path.Combine(root, projectRoot);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildOutput(file))
                {
                    continue;
                }

                ScanFile(file, root, offenders);
            }
        }

        Assert.True(offenders.Count == 0,
            "常量与枚举成员必须使用 PascalCase（禁止 SCREAMING_SNAKE），违规清单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    private static void ScanFile(string file, string root, List<string> offenders)
    {
        var lines = File.ReadAllLines(file);
        var relative = Path.GetRelativePath(root, file);
        var enumDepth = 0;
        var enumPending = false;

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var trimmed = line.TrimStart();

            if (enumDepth > 0)
            {
                enumDepth += CountBraceDelta(line);
                if (enumDepth <= 0)
                {
                    continue;
                }

                if (IsComment(trimmed) || trimmed.StartsWith('['))
                {
                    continue;
                }

                var member = EnumMember.Match(line);
                if (member.Success && IsMemberViolation(member.Groups[1].Value))
                {
                    offenders.Add($"{relative}:{index + 1} → 枚举成员 {member.Groups[1].Value}");
                }

                continue;
            }

            if (enumPending)
            {
                var pendingDelta = CountBraceDelta(line);
                if (pendingDelta > 0)
                {
                    enumPending = false;
                    enumDepth = pendingDelta;
                }

                continue;
            }

            if (EnumStart.IsMatch(line))
            {
                var startDelta = CountBraceDelta(line);
                if (startDelta > 0)
                {
                    enumDepth = startDelta;
                }
                else if (!line.Contains('{', StringComparison.Ordinal))
                {
                    enumPending = true;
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

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsComment(string trimmed)
        => trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith('*')
            || trimmed.StartsWith("/*", StringComparison.Ordinal);

    /// <summary>bin/Debug/net10.0/ 向上 5 级 = backend/（与 DependencyTests 保持一致）</summary>
    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
