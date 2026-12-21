using System.Text.RegularExpressions;

using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 技能资产（<c>sys_ai_skill</c>）：名称全局唯一且永久保留（含逻辑删除墓碑），创建后不可改名；
/// 唯一可变部分是启停状态与逻辑删除生命周期。版本快照见 <see cref="SysAiSkillVersion"/>。
/// </summary>
public sealed partial class SysAiSkill : LogicalDeleteEntity, IAggregateRoot
{
    public const int MaxNameLength = 100;

    private static readonly Regex NamePattern = GetNamePatternRegex();

    public long Id { get; set; }

    /// <summary>技能名（唯一；同时是工具名 <c>skill_{name}</c> 与授权键 <c>skill:{name}</c> 的来源）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>状态（0 启用 1 停用；停用即全部版本从工具目录消失）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>逻辑删除时间（回收任务按此计算宽限期）</summary>
    public DateTime? DeleteTime { get; set; }

    public bool IsEnabled => Status == SystemConstants.Normal;

    public static SysAiSkill Create(string? name)
        => new() { Name = NormalizeName(name) };

    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("技能名不能为空");
        }

        var normalized = name.Trim();
        if (normalized.Length > MaxNameLength || !NamePattern.IsMatch(normalized))
        {
            throw new DomainException("技能名必须是 1–100 位字母/数字开头，可含 ._- 的字符串");
        }
        return normalized;
    }

    public void Disable() => Status = SystemConstants.Disable;

    public void Enable() => Status = SystemConstants.Normal;

    public void SoftDelete(DateTime utcNow)
    {
        DelFlag = "1";
        DeleteTime = utcNow;
    }

    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._-]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetNamePatternRegex();
}
