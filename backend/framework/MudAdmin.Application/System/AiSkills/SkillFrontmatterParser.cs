using System.Text.RegularExpressions;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>SKILL.md frontmatter 解析：要求 name / description，返回去掉 frontmatter 的正文。</summary>
internal static class SkillFrontmatterParser
{
    private static readonly Regex FrontmatterDelimiter = new("^-{3,}\\s*$", RegexOptions.Compiled);

    internal static (string Name, string Description, string Body) Parse(string content)
    {
        var lines = content.Split('\n');
        if (lines.Length == 0 || !FrontmatterDelimiter.IsMatch(lines[0].TrimEnd('\r')))
        {
            throw new ServiceException("SKILL.md 必须以 frontmatter（---）开头并声明 name 与 description");
        }

        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var end = -1;
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (FrontmatterDelimiter.IsMatch(line))
            {
                end = i;
                break;
            }
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim().Trim('"', '\'');
            if (key.Length > 0 && value.Length > 0)
            {
                meta[key] = value;
            }
        }
        if (end < 0)
        {
            throw new ServiceException("SKILL.md frontmatter 缺少结束分隔线（---）");
        }
        if (!meta.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
        {
            throw new ServiceException("SKILL.md frontmatter 缺少 name");
        }
        if (!meta.TryGetValue("description", out var description) || string.IsNullOrWhiteSpace(description))
        {
            throw new ServiceException("SKILL.md frontmatter 缺少 description");
        }

        var body = string.Join('\n', lines[(end + 1)..]).TrimStart('\r', '\n');
        if (body.Length == 0)
        {
            throw new ServiceException("SKILL.md 正文不能为空");
        }

        try
        {
            // 名称合法性与正文/描述上限由领域层单一裁决，这里提前失败给出可读诊断；
            // 指纹 / 字节数为版本行创建参数，此处置占位值，不参与诊断结论。
            _ = SysAiSkill.NormalizeName(name);
            _ = SysAiSkillVersion.Create(1, 1, description, body, null, 1,
                new string('0', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }
        return (name.Trim(), description.Trim(), body);
    }
}
