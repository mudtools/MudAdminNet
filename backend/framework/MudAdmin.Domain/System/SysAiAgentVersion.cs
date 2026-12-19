using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 智能体版本（sys_ai_agent_version）。草稿可修改；发布后配置与知识引用不可变；
/// 再次发布由仓储在同一事务内 CAS 归档旧版并发布新版。
/// </summary>
public sealed partial class SysAiAgentVersion : ConcurrencyEntity, IAggregateRoot
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Archived = "Archived";

    private static readonly Regex HashPattern = GetHashPatternRegex();

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>所属智能体</summary>
    public long AgentId { get; set; }

    /// <summary>智能体内递增版本号</summary>
    public int VersionNo { get; set; }

    /// <summary>Draft / Published / Archived</summary>
    public string Status { get; set; } = Draft;

    /// <summary>规范化配置 JSON；发布时包含冻结的提示词正文</summary>
    public string ConfigJson { get; set; } = string.Empty;

    /// <summary>配置 JSON 的 SHA-256 小写十六进制</summary>
    public string ConfigHash { get; set; } = string.Empty;

    /// <summary>发布时间（UTC；归档后保留）</summary>
    public DateTime? PublishedAt { get; set; }

    public static SysAiAgentVersion CreateDraft(long agentId, int versionNo, string configJson, string configHash)
    {
        if (agentId <= 0)
        {
            throw new DomainException("智能体主键不能为空");
        }
        if (versionNo < 1)
        {
            throw new DomainException("智能体版本号必须大于零");
        }
        if (string.IsNullOrWhiteSpace(configJson))
        {
            throw new DomainException("智能体配置不能为空");
        }
        if (string.IsNullOrWhiteSpace(configHash) || !HashPattern.IsMatch(configHash))
        {
            throw new DomainException("智能体配置哈希不合法");
        }

        return new SysAiAgentVersion
        {
            AgentId = agentId,
            VersionNo = versionNo,
            Status = Draft,
            ConfigJson = configJson,
            ConfigHash = configHash.ToLowerInvariant()
        };
    }

    public void UpdateDraft(string configJson, string configHash)
    {
        if (Status != Draft)
        {
            throw new DomainException("只有草稿版本可以修改配置");
        }
        if (string.IsNullOrWhiteSpace(configJson))
        {
            throw new DomainException("智能体配置不能为空");
        }
        if (string.IsNullOrWhiteSpace(configHash) || !HashPattern.IsMatch(configHash))
        {
            throw new DomainException("智能体配置哈希不合法");
        }

        ConfigJson = configJson;
        ConfigHash = configHash.ToLowerInvariant();
    }

    public void Publish(DateTime publishedAtUtc)
    {
        if (Status != Draft)
        {
            throw new DomainException("只有草稿版本可以发布");
        }
        if (publishedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new DomainException("发布时间必须使用 UTC");
        }

        Status = Published;
        PublishedAt = publishedAtUtc;
    }

    public void Archive()
    {
        if (Status != Published)
        {
            throw new DomainException("只有已发布版本可以归档");
        }
        Status = Archived;
    }

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.Compiled)]
    private static partial Regex GetHashPatternRegex();
}
