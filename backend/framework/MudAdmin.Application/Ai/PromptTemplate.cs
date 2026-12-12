using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 槽位提示词模板的最小实现（docs/需求说明-05-AI.md §5.1.4）：解析 <c>{{变量}}</c>、按白名单渲染、比较变量集。
/// <para>
/// <b>为什么未知变量原样保留</b>：占位符写错时若静默替换为空，模型会收到「指令空洞」却无任何痕迹；
/// 保留原文可在日志与试跑中直接看见 <c>{{xxx}}</c>，把错误变成可观察现象而不是静默失效。
/// </para>
/// </summary>
public static partial class PromptTemplate
{
    /// <summary>可用变量名：仅接受字母/数字/下划线（与前端 chips 的正则一致）。</summary>
    [GeneratedRegex(@"\{\{\s*([a-zA-Z0-9_]+)\s*\}\}", RegexOptions.Compiled)]
    private static partial Regex VariablePattern();

    /// <summary>解析正文中出现的全部变量名（已去重、按首次出现顺序）。</summary>
    public static IReadOnlyList<string> ParseVariables(string? content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        var result = new List<string>();
        foreach (var match in VariablePattern().Matches(content))
        {
            var name = ((Match)match).Groups[1].Value;
            if (!result.Contains(name, StringComparer.Ordinal))
            {
                result.Add(name);
            }
        }

        return result;
    }

    /// <summary>已知变量替换；未知变量保持原样（可观察，不静默吞）。</summary>
    public static string Render(string? content, IReadOnlyDictionary<string, string> values)
    {
        if (string.IsNullOrEmpty(content))
        {
            return string.Empty;
        }

        if (values.Count == 0)
        {
            return content;
        }

        return VariablePattern().Replace(content, match =>
        {
            var name = match.Groups[1].Value;
            return values.TryGetValue(name, out var value) ? value : match.Value;
        });
    }

    /// <summary>找出正文里超出槽位白名单的变量（保存校验与详情红标共用同一判据）。</summary>
    public static IReadOnlyList<string> FindUnknownVariables(string? content, IReadOnlyList<string> allowed)
        => ParseVariables(content)
            .Where(name => !allowed.Contains(name, StringComparer.Ordinal))
            .ToArray();

    /// <summary>
    /// 保存校验入口：槽位正文只允许使用该槽位声明的变量；普通提示词不做此校验（正文可能含 <c>{{}}</c> 字面量）。
    /// 返回 null 表示通过，否则返回可直接抛给用户的中文消息。
    /// </summary>
    public static string? ValidateSlotVariables(AiPromptSlotDefinition slot, string? content)
    {
        var unknown = FindUnknownVariables(content, slot.Variables);
        if (unknown.Count == 0)
        {
            return null;
        }

        var allowed = slot.Variables.Count == 0 ? "该槽位不支持变量" : string.Join("、", slot.Variables);
        return $"提示词'{slot.Key}'是平台槽位，只允许使用变量：{allowed}"
               + $"；未知变量：{string.Join("、", unknown)}";
    }

    /// <summary>保存校验（抛出业务异常）：供新增/修改/回滚共用，保证三条入口同一判据。</summary>
    public static void EnsureSlotVariables(string promptKey, string? content)
    {
        if (AiPromptSlots.Find(promptKey) is not { } slot)
        {
            return;
        }

        if (ValidateSlotVariables(slot, content) is { } error)
        {
            throw new ServiceException(error);
        }
    }
}
