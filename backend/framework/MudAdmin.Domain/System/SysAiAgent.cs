using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 智能体资产（sys_ai_agent）。Key 稳定且全局唯一；内置助手只允许停用和编辑，不可删除。
/// 发布版本独立保存，源资产变更不改变已发布快照。
/// 可见端是<b>资产级治理属性</b>（与状态同级），变更立即影响已发布版本对外可见性。
/// </summary>
public sealed class SysAiAgent : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxAgentKeyLength = 100;
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;

    /// <summary>图标（Iconify 名称，如 lucide:bot）最大长度；留空表示未设置</summary>
    public const int MaxIconLength = 64;

    /// <summary>可见端分隔符（与 sys_client.access_path 同构，保持逗号串形态）</summary>
    public const string VisibleDomainsSeparator = ",";

    /// <summary>可见端串最大长度（admin,biz,app 全集 13 字符，留冗余）</summary>
    public const int MaxVisibleDomainsLength = 32;

    private static readonly Regex KeyPattern = new("^[a-z][a-z0-9._-]*$", RegexOptions.Compiled);

    /// <summary>支持的端取值（新增端必须同步 SysMenuDomains 与客户端种子）</summary>
    public static IReadOnlySet<string> SupportedDomains { get; } =
        new HashSet<string>(StringComparer.Ordinal) { AdminDomain, BizDomain, AppDomain };

    /// <summary>管理域（治理侧）</summary>
    public const string AdminDomain = "admin";

    /// <summary>业务端域</summary>
    public const string BizDomain = "biz";

    /// <summary>移动端域</summary>
    public const string AppDomain = "app";

    /// <summary>默认可见端：未显式配置时只在治理侧可见，避免新智能体意外对外暴露</summary>
    public const string DefaultVisibleDomains = AdminDomain;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>稳定键（全局唯一，创建后不可修改）</summary>
    public string AgentKey { get; set; } = string.Empty;

    /// <summary>名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>说明</summary>
    public string? Description { get; set; }

    /// <summary>
    /// 图标（Iconify 名称，如 <c>lucide:bot</c>）；资产级展示属性，修改立即生效（无需发布）。
    /// 留空时各端回退到统一的机器人图标。
    /// </summary>
    public string? Icon { get; set; }

    /// <summary>状态（0 启用 / 1 停用）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>
    /// 适用端（逗号分隔，取值 admin/biz/app，规范化后按固定顺序排列）。
    /// 为空视为 admin，绝不允许"空 = 全部可见"。
    /// </summary>
    public string VisibleDomains { get; set; } = DefaultVisibleDomains;

    /// <summary>是否内置（内置助手不可删除）</summary>
    public bool IsBuiltIn { get; set; }

    public bool IsEnabled => Status == SystemConstants.Normal;

    public static SysAiAgent Create(string? agentKey, string? name, string? description, string? status,
        bool isBuiltIn = false, string? visibleDomains = null, string? icon = null)
    {
        return new SysAiAgent
        {
            AgentKey = NormalizeKey(agentKey),
            Name = NormalizeName(name),
            Description = NormalizeDescription(description),
            Status = NormalizeStatus(status),
            VisibleDomains = NormalizeVisibleDomains(visibleDomains),
            Icon = NormalizeIcon(icon),
            IsBuiltIn = isBuiltIn
        };
    }

    public void UpdateDetails(string? name, string? description, string? status)
    {
        Name = NormalizeName(name);
        Description = NormalizeDescription(description);
        Status = NormalizeStatus(status);
    }

    /// <summary>更新图标；<c>null</c> 表示不变更（PATCH 语义），空串 / "#" 视为清除。</summary>
    public void UpdateIcon(string? icon)
    {
        if (icon is null)
        {
            return;
        }
        Icon = NormalizeIcon(icon);
    }

    /// <summary>更新适用端；<c>null</c> 表示不变更（PATCH 语义），空串回落到默认 admin。</summary>
    public void UpdateVisibleDomains(string? visibleDomains)
    {
        if (visibleDomains is null)
        {
            return;
        }
        VisibleDomains = NormalizeVisibleDomains(visibleDomains);
    }

    /// <summary>当前端是否可用（<paramref name="domain"/> 为空按管理端处理）</summary>
    public bool AllowsDomain(string? domain)
    {
        var target = string.IsNullOrWhiteSpace(domain) ? AdminDomain : domain.Trim().ToLowerInvariant();
        return SplitDomains(VisibleDomains).Contains(target, StringComparer.Ordinal);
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

    /// <summary>
    /// 规范化图标：去空白；空串与历史占位 "#" 统一按未设置（null）处理；超长直接拒绝，
    /// 避免把任意长文本写进资产表。取值应为 Iconify 名称（如 <c>lucide:bot</c>）。
    /// </summary>
    public static string? NormalizeIcon(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon) || icon!.Trim() == "#")
        {
            return null;
        }
        var value = icon.Trim();
        if (value.Length > MaxIconLength)
        {
            throw new DomainException($"智能体图标不能超过 {MaxIconLength} 个字符");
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

    /// <summary>
    /// 规范化可见端：小写、去重、按 admin→biz→app 固定顺序拼接，保证同集合只有一种落库形态。
    /// 空值回落 <see cref="DefaultVisibleDomains"/>；出现未知端直接拒绝（防止拼写错误导致"永久不可见"）。
    /// </summary>
    public static string NormalizeVisibleDomains(string? visibleDomains)
    {
        var values = SplitDomains(visibleDomains);
        if (values.Count == 0)
        {
            return DefaultVisibleDomains;
        }

        var unknown = values.Where(value => !SupportedDomains.Contains(value)).ToArray();
        if (unknown.Length > 0)
        {
            throw new DomainException($"智能体适用端只支持 admin/biz/app，非法取值：{string.Join("、", unknown)}");
        }

        var ordered = SupportedDomains.Where(values.Contains);
        var normalized = string.Join(VisibleDomainsSeparator, ordered);
        if (normalized.Length > MaxVisibleDomainsLength)
        {
            throw new DomainException($"智能体适用端配置不能超过 {MaxVisibleDomainsLength} 个字符");
        }
        return normalized;
    }

    private static List<string> SplitDomains(string? visibleDomains)
        => string.IsNullOrWhiteSpace(visibleDomains)
            ? []
            : visibleDomains.Split([VisibleDomainsSeparator, ";"],
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(value => value.ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();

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
