using System.Globalization;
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
    /// 组装注入给模型的技能内容：元信息、资源清单（只有路径与摘要，不注入全文）、正文。
    /// 上限是「整个注入块」的预算：元信息 / 资源清单 / 正文共享，只截正文会让标记与截断说明把总量顶穿。
    /// </summary>
    public static string BuildContent(AiPublishedSkillPackage package, int maxInjectChars)
    {
        ArgumentNullException.ThrowIfNull(package);
        var limit = Math.Max(1, maxInjectChars);
        var newline = Environment.NewLine.Length;
        var tailLength = EndMarker.Length + newline;

        var builder = new StringBuilder();
        builder.AppendLine(StartMarker);
        builder.AppendLine(CultureInfo.InvariantCulture, $"技能包：{package.Name}（版本 v{package.Version}）");
        if (!string.IsNullOrWhiteSpace(package.Description))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"简介：{package.Description}");
        }

        if (package.Resources.Count > 0)
        {
            builder.AppendLine("附带资源（只读引用，需要时请按路径说明去读取，不要臆造内容）：");
            foreach (var resource in package.Resources)
            {
                var summary = string.IsNullOrWhiteSpace(resource.Summary) ? "无摘要" : resource.Summary;
                builder.AppendLine(CultureInfo.InvariantCulture, $"- {resource.Path}（{resource.Bytes} 字节）{summary}");
            }
        }

        builder.AppendLine("技能正文：");
        var body = package.Content;
        if (builder.Length + body.Length + tailLength <= limit)
        {
            builder.Append(body);
            builder.AppendLine(EndMarker);
            return builder.ToString();
        }

        // 超预算：正文为共享预算让位；起止标记属防注入隔离边界，任何情况下都不截掉
        var notice = $"（技能内容已按单工具注入上限 {limit} 字符截断，完整内容请查技能包资源或联系管理员）";
        var available = limit - builder.Length - notice.Length - tailLength - newline;
        if (available < 1)
        {
            // 预算小到连标记与说明都装不下：仍保留边界与说明，允许轻微超限（单条护栏继续兜底）
            available = 1;
        }

        builder.Append(body.Length <= available ? body : body[..available]);
        builder.AppendLine();
        builder.Append(notice);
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
