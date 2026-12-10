using System.Text;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 技能工具（<c>skill_{name}</c>）运行期装配的唯一口径（PRD-23 §3.5）：
/// 工具结果只包含「正文 + 资源清单摘要」，并用边界标记把不可信内容与模型自身指令隔离。
/// </summary>
public static class AiSkillToolBuilder
{
    /// <summary>注入内容的起始边界标记（防注入：与模型自身指令物理分隔）</summary>
    public const string StartMarker = "<<<技能指令开始>>>";

    /// <summary>注入内容的结束边界标记</summary>
    public const string EndMarker = "<<<技能指令结束>>>";

    /// <summary>构建技能工具名（skill_{name}）。</summary>
    public static string ToolName(string skillName) => $"skill_{skillName}";

    /// <summary>
    /// 组装注入给模型的技能内容：元信息、资源清单（只有路径与摘要，不注入全文）、正文（超长截断并标注）。
    /// </summary>
    public static string BuildContent(AiPublishedSkillPackage package, int maxInjectChars)
    {
        ArgumentNullException.ThrowIfNull(package);
        var limit = Math.Max(1, maxInjectChars);
        var builder = new StringBuilder();
        builder.AppendLine(StartMarker);
        builder.AppendLine($"技能包：{package.Name}（版本 v{package.Version}）");
        if (!string.IsNullOrWhiteSpace(package.Description))
        {
            builder.AppendLine($"简介：{package.Description}");
        }

        if (package.Resources.Count > 0)
        {
            builder.AppendLine("附带资源（只读引用，需要时请按路径说明去读取，不要臆造内容）：");
            foreach (var resource in package.Resources)
            {
                var summary = string.IsNullOrWhiteSpace(resource.Summary) ? "无摘要" : resource.Summary;
                builder.AppendLine($"- {resource.Path}（{resource.Bytes} 字节）{summary}");
            }
        }

        builder.AppendLine("技能正文：");
        var body = package.Content;
        if (body.Length <= limit)
        {
            builder.Append(body);
        }
        else
        {
            builder.Append(body[..limit]);
            builder.AppendLine();
            builder.AppendLine($"（正文已按单工具注入上限 {limit} 字符截断，完整内容请查技能包资源或联系管理员）");
        }
        builder.AppendLine(EndMarker);
        return builder.ToString();
    }

    /// <summary>技能工具描述：让模型判断何时加载该技能。</summary>
    public static string BuildDescription(AiPublishedSkillPackage package)
    {
        var summary = Summarize(package.Description);
        return $"按需加载技能包「{package.Name}」的完整指令与资源清单"
               + (summary is null ? "；仅在用户任务与该技能领域相关时使用。" : $"：{summary}");
    }

    private static string? Summarize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var firstLine = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0];
        return firstLine.Length <= 80 ? firstLine : firstLine[..80] + "…";
    }
}
