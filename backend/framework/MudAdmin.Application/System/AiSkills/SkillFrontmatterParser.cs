using System.Globalization;
using System.Text.RegularExpressions;

using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>
/// SKILL.md frontmatter 解析：要求 name / description，可选结构化元数据（version / tags / intents /
/// priority / bound_tools / required_permissions / mcp_server_ids / variables），返回去掉 frontmatter 的正文。
/// 仅支持本项目声明的 YAML 子集（标量、行内/块级字符串列表、整数），未知字段一律拒绝。
/// </summary>
internal static class SkillFrontmatterParser
{
    private static readonly Regex FrontmatterDelimiter = new("^-{3,}\\s*$", RegexOptions.Compiled);

    private static readonly HashSet<string> ScalarKeys = new(StringComparer.OrdinalIgnoreCase)
        { "name", "description", "version", "priority" };

    private static readonly HashSet<string> ListKeys = new(StringComparer.OrdinalIgnoreCase)
        { "tags", "intents", "bound_tools", "required_permissions", "mcp_server_ids", "variables" };

    internal static (string Name, string Description, AiSkillMetadata Metadata, string Body) Parse(string content)
    {
        var lines = content.Split('\n');
        if (lines.Length == 0 || !FrontmatterDelimiter.IsMatch(lines[0].TrimEnd('\r')))
        {
            throw new ServiceException("SKILL.md 必须以 frontmatter（---）开头并声明 name 与 description");
        }

        var scalars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lists = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var end = -1;
        string? currentListKey = null;
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (FrontmatterDelimiter.IsMatch(line))
            {
                end = i;
                break;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var trimmed = line.TrimStart();
            if (trimmed.StartsWith('-'))
            {
                if (currentListKey is null)
                {
                    throw new ServiceException("SKILL.md frontmatter 的列表项缺少所属字段");
                }
                var item = Unquote(trimmed[1..].Trim());
                if (item.Length > 0)
                {
                    lists[currentListKey].Add(item);
                }
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }
            var key = line[..separator].Trim();
            var rawValue = StripComment(line[(separator + 1)..]).Trim();
            if (!ScalarKeys.Contains(key) && !ListKeys.Contains(key))
            {
                throw new ServiceException($"SKILL.md frontmatter 含未知字段：{key}");
            }
            if (ListKeys.Contains(key))
            {
                currentListKey = key;
                lists[key] = ParseInlineList(rawValue);
            }
            else
            {
                currentListKey = null;
                if (rawValue.Length > 0)
                {
                    scalars[key] = Unquote(rawValue);
                }
            }
        }
        if (end < 0)
        {
            throw new ServiceException("SKILL.md frontmatter 缺少结束分隔线（---）");
        }
        if (!scalars.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
        {
            throw new ServiceException("SKILL.md frontmatter 缺少 name");
        }
        if (!scalars.TryGetValue("description", out var description) || string.IsNullOrWhiteSpace(description))
        {
            throw new ServiceException("SKILL.md frontmatter 缺少 description");
        }

        var metadata = BuildMetadata(scalars, lists);
        try
        {
            metadata.EnsureValid();
            // 名称合法性与正文/描述上限由领域层单一裁决，这里提前失败给出可读诊断；
            // 指纹 / 字节数为版本行创建参数，此处置占位值，不参与诊断结论。
            _ = SysAiSkill.NormalizeName(name);
            _ = SysAiSkillVersion.Create(1, 1, description, BodyOf(lines, end), metadata.Serialize(), 1,
                new string('0', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }

        return (name.Trim(), description.Trim(), metadata, BodyOf(lines, end));
    }

    private static AiSkillMetadata BuildMetadata(Dictionary<string, string> scalars,
        Dictionary<string, List<string>> lists)
    {
        var priority = 0;
        if (scalars.TryGetValue("priority", out var priorityText)
            && !int.TryParse(priorityText, NumberStyles.Integer, CultureInfo.InvariantCulture, out priority))
        {
            throw new ServiceException("SKILL.md frontmatter 的 priority 必须是整数");
        }

        return new AiSkillMetadata
        {
            Version = scalars.GetValueOrDefault("version"),
            Tags = List(lists, "tags"),
            Intents = List(lists, "intents"),
            Priority = priority,
            BoundTools = List(lists, "bound_tools"),
            RequiredPermissions = List(lists, "required_permissions"),
            McpServerIds = List(lists, "mcp_server_ids"),
            Variables = List(lists, "variables")
        };
    }

    private static string[] List(Dictionary<string, List<string>> lists, string key)
        => lists.TryGetValue(key, out var values) ? values.ToArray() : [];

    private static List<string> ParseInlineList(string value)
    {
        if (value.Length == 0)
        {
            return [];
        }
        if (!value.StartsWith('[') || !value.EndsWith(']'))
        {
            throw new ServiceException($"SKILL.md frontmatter 的列表字段格式不正确：{value}");
        }
        return SplitInlineItems(value[1..^1]);
    }

    /// <summary>按逗号切分行内列表，引号内的逗号不切分。</summary>
    private static List<string> SplitInlineItems(string value)
    {
        var items = new List<string>();
        var start = 0;
        var quote = '\0';
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
                continue;
            }
            if (character is '"' or '\'')
            {
                quote = character;
                continue;
            }
            if (character == ',')
            {
                items.Add(value[start..i].Trim());
                start = i + 1;
            }
        }
        items.Add(value[start..].Trim());
        return items.Where(item => item.Length > 0).Select(Unquote).ToList();
    }

    private static string StripComment(string value)
    {
        var quote = '\0';
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
                continue;
            }
            if (character is '"' or '\'')
            {
                quote = character;
                continue;
            }
            if (character == '#' && (i == 0 || char.IsWhiteSpace(value[i - 1])))
            {
                return value[..i];
            }
        }
        return value;
    }

    private static string Unquote(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == trimmed[^1] && trimmed[0] is '"' or '\'')
        {
            return trimmed[1..^1];
        }
        return trimmed;
    }

    private static string BodyOf(string[] lines, int end)
        => string.Join('\n', lines[(end + 1)..]).TrimStart('\r', '\n');
}
