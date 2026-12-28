using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 方法级行数判据（切片共用）：先把注释与字符串字面量内容清空避免花括号误计，
/// 再对每个花括号块回看签名判定是否为方法声明，最后按有效代码行计数。
/// 工作流模块与文档模块的单方法门禁共用本判据，避免两套口径各自漂移。
/// </summary>
internal static class MethodLengthScan
{
    /// <summary>超长方法样本：方法名与有效代码行数（含签名首行与闭合括号行）。</summary>
    internal readonly record struct MethodSpan(string Name, int EffectiveLines);

    /// <summary>方法声明识别：标识符 + 可选泛型实参，位于签名片段结尾。</summary>
    private static readonly Regex MethodNamePattern = new(
        @"(?<name>[A-Za-z_]\w*)\s*(?:<[^<>]*>)?\s*$", RegexOptions.Compiled);

    private static readonly Regex AttributePattern = new(@"\[[^\]]*\]", RegexOptions.Compiled);

    private static readonly HashSet<string> MethodModifierTokens = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "async", "virtual",
        "override", "sealed", "partial", "extern", "unsafe", "required", "readonly", "ref",
    };

    /// <summary>控制流关键字：同名花括号块不是方法体。</summary>
    private static readonly HashSet<string> ControlFlowNames = new(StringComparer.Ordinal)
    {
        "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "fixed",
        "return", "else", "do", "try", "finally", "delegate", "checked", "unchecked",
    };

    /// <summary>类型声明关键字：主构造函数与嵌套类型声明不按方法统计。</summary>
    private static readonly HashSet<string> TypeDeclarationTokens = new(StringComparer.Ordinal)
    {
        "class", "record", "struct", "interface", "enum",
    };

    public static List<MethodSpan> OversizedInFile(string path, int maxLines)
        => OversizedInSource(File.ReadAllText(path), maxLines);

    public static List<MethodSpan> OversizedInSource(string source, int maxLines)
    {
        var lines = source.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        var blanked = BlankCommentsAndStrings(source);
        var results = new List<MethodSpan>();
        var openBraces = new Stack<(int SignatureStart, string? Name)>();

        for (var i = 0; i < blanked.Length; i++)
        {
            if (blanked[i] == '{')
            {
                var start = ResolveSignatureStart(blanked, i);
                openBraces.Push((start, ResolveMethodName(blanked, start, i)));
            }
            else if (blanked[i] == '}' && openBraces.Count > 0)
            {
                var (signatureStart, name) = openBraces.Pop();
                if (name is null)
                {
                    continue;
                }

                var startLine = LineOf(source, signatureStart);
                var endLine = LineOf(source, i);
                var effective = GodClassArchitectureTests.CountEffectiveLines(
                    lines.Skip(startLine - 1).Take(endLine - startLine + 1).ToArray());
                if (effective > maxLines)
                {
                    results.Add(new MethodSpan(name, effective));
                }
            }
        }

        return results;
    }

    /// <summary>签名起点：自花括号向前回溯到最近的分号或花括号。</summary>
    private static int ResolveSignatureStart(char[] blanked, int braceIndex)
    {
        for (var i = braceIndex - 1; i >= 0; i--)
        {
            if (blanked[i] is ';' or '{' or '}')
            {
                return i + 1;
            }
        }
        return 0;
    }

    private static string? ResolveMethodName(char[] blanked, int start, int braceIndex)
    {
        // 先剔除特性：特性实参里的圆括号不是方法参数列表（如 [JsonConverter(typeof(X))]）
        var signature = AttributePattern.Replace(new string(blanked, start, braceIndex - start), "");
        var paren = signature.IndexOf('(');
        if (paren <= 0)
        {
            return null;
        }

        var beforeParen = signature.Substring(0, paren);
        var match = MethodNamePattern.Match(beforeParen);
        if (!match.Success)
        {
            return null;
        }

        var name = match.Groups["name"].Value;
        var prefix = AttributePattern.Replace(beforeParen.Substring(0, match.Groups["name"].Index), "");
        var tokens = prefix.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var index = 0;
        while (index < tokens.Length && MethodModifierTokens.Contains(tokens[index]))
        {
            index++;
        }

        var rest = tokens.Skip(index).ToArray();
        if (rest.Length == 0 || rest.Any(token => token == "new" || token.Contains('=')))
        {
            return null;
        }
        if (TypeDeclarationTokens.Contains(rest[^1]) || prefix.Contains("=>", StringComparison.Ordinal))
        {
            return null;
        }
        return ControlFlowNames.Contains(name) ? null : name;
    }

    /// <summary>把注释与字符串字面量内容替换为空格（保留长度与换行），避免其中的花括号干扰配对。</summary>
    internal static char[] BlankCommentsAndStrings(string source)
    {
        var chars = source.ToCharArray();
        var i = 0;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '/' && i + 1 < chars.Length && chars[i + 1] == '/')
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                while (i < chars.Length && chars[i] != '\n')
                {
                    chars[i++] = ' ';
                }
                continue;
            }
            if (c == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                while (i < chars.Length && !(chars[i] == '*' && i + 1 < chars.Length && chars[i + 1] == '/'))
                {
                    if (chars[i] != '\n')
                    {
                        chars[i] = ' ';
                    }
                    i++;
                }
                if (i + 1 < chars.Length)
                {
                    chars[i] = ' ';
                    chars[i + 1] = ' ';
                    i += 2;
                }
                continue;
            }
            if (c == '@' && i + 1 < chars.Length && chars[i + 1] == '"')
            {
                i = BlankVerbatimString(chars, i + 1);
                continue;
            }
            if (c == '$' && i + 1 < chars.Length && chars[i + 1] == '"')
            {
                i = BlankRegularString(chars, i + 1);
                continue;
            }
            if (c == '"')
            {
                i = BlankRegularString(chars, i);
                continue;
            }
            if (c == '\'')
            {
                i = BlankCharLiteral(chars, i);
                continue;
            }
            i++;
        }

        return chars;
    }

    private static int BlankRegularString(char[] chars, int start)
    {
        var i = start;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '\\' && i + 1 < chars.Length)
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                continue;
            }
            chars[i] = ' ';
            if (c == '"')
            {
                return i + 1;
            }
            i++;
        }
        return i;
    }

    private static int BlankVerbatimString(char[] chars, int start)
    {
        var i = start;
        while (i < chars.Length)
        {
            if (chars[i] == '"')
            {
                chars[i] = ' ';
                if (i + 1 < chars.Length && chars[i + 1] == '"')
                {
                    chars[i + 1] = ' ';
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            if (chars[i] != '\n')
            {
                chars[i] = ' ';
            }
            i++;
        }
        return i;
    }

    private static int BlankCharLiteral(char[] chars, int start)
    {
        var i = start;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '\\' && i + 1 < chars.Length)
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                continue;
            }
            chars[i] = ' ';
            if (c == '\'')
            {
                return i + 1;
            }
            i++;
        }
        return i;
    }

    private static int LineOf(string source, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < source.Length; i++)
        {
            if (source[i] == '\n')
            {
                line++;
            }
        }
        return line;
    }
}
