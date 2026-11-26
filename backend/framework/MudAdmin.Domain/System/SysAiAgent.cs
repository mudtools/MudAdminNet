using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 智能体资产（sys_ai_agent）。Key 稳定且全局唯一；内置助手只允许停用和编辑，不可删除。
/// 发布版本独立保存，源资产变更不改变已发布快照。
/// </summary>
public sealed class SysAiAgent : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxAgentKeyLength = 100;
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;

    private static readonly Regex KeyPattern = new("^[a-z][a-z0-9._-]*$", RegexOptions.Compiled);

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>稳定键（全局唯一，创建后不可修改）</summary>
    public string AgentKey { get; set; } = string.Empty;

    /// <summary>名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>说明</summary>
    public string? Description { get; set; }

    /// <summary>状态（0 启用 / 1 停用）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>是否内置（内置助手不可删除）</summary>
    public bool IsBuiltIn { get; set; }

    public bool IsEnabled => Status == SystemConstants.Normal;

    public static SysAiAgent Create(string? agentKey, string? name, string? description, string? status,
        bool isBuiltIn = false)
    {
        return new SysAiAgent
        {
            AgentKey = NormalizeKey(agentKey),
            Name = NormalizeName(name),
            Description = NormalizeDescription(description),
            Status = NormalizeStatus(status),
            IsBuiltIn = isBuiltIn
        };
    }

    public void UpdateDetails(string? name, string? description, string? status)
    {
        Name = NormalizeName(name);
        Description = NormalizeDescription(description);
        Status = NormalizeStatus(status);
    }

    public void ChangeStatus(string? status) => Status = NormalizeStatus(status);

    public void EnsureCanDelete()
    {
        if (IsBuiltIn)
        {
            throw new DomainException("内置系统助手不可删除");
        }
    }

    public static bool IsValidKey(string? agentKey)
        => !string.IsNullOrWhiteSpace(agentKey) && agentKey.Trim().Length <= MaxAgentKeyLength
           && KeyPattern.IsMatch(agentKey.Trim());

    public static string NormalizeKey(string? agentKey)
    {
        if (string.IsNullOrWhiteSpace(agentKey))
        {
            throw new DomainException("智能体标识不能为空");
        }

        var key = agentKey.Trim();
        if (key.Length > MaxAgentKeyLength || !KeyPattern.IsMatch(key))
        {
            throw new DomainException("智能体标识只允许小写字母、数字、点、连字符与下划线，且必须以字母开头");
        }
        return key;
    }

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("智能体名称不能为空");
        }
        var value = name.Trim();
        if (value.Length > MaxNameLength)
        {
            throw new DomainException($"智能体名称不能超过 {MaxNameLength} 个字符");
        }
        return value;
    }

    private static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }
        var value = description.Trim();
        return value.Length > MaxDescriptionLength ? value[..MaxDescriptionLength] : value;
    }

    private static string NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return SystemConstants.Normal;
        }
        var value = status.Trim();
        return value is SystemConstants.Normal or SystemConstants.Disable
            ? value
            : throw new DomainException("智能体状态只支持 0（启用）或 1（停用）");
    }
}
