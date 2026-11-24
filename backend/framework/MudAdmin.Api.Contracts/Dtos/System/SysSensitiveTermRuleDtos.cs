namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>业务敏感词规则视图对象（管理端列表/详情）。</summary>
public class SysSensitiveTermRuleVo
{
    /// <summary>规则ID</summary>
    public long RuleId { get; set; }

    /// <summary>真实敏感词</summary>
    public string? Term { get; set; }

    /// <summary>展示别名</summary>
    public string? Alias { get; set; }

    /// <summary>是否启用</summary>
    public bool Enabled { get; set; }

    /// <summary>生效起点（UTC，含）</summary>
    public DateTime? EffectiveFrom { get; set; }

    /// <summary>生效终点（UTC，不含）</summary>
    public DateTime? EffectiveTo { get; set; }

    /// <summary>豁免角色标识（逗号分隔）</summary>
    public string? ExemptRoleKeys { get; set; }

    /// <summary>豁免权限标识（逗号分隔）</summary>
    public string? ExemptPerms { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>乐观锁版本号（编辑回传做强 CAS）</summary>
    public int? Version { get; set; }
}

/// <summary>业务敏感词规则业务对象（新增/修改入参）。</summary>
public class SysSensitiveTermRuleBo
{
    /// <summary>规则ID（编辑必填）</summary>
    public long? RuleId { get; set; }

    /// <summary>真实敏感词</summary>
    public string? Term { get; set; }

    /// <summary>展示别名</summary>
    public string? Alias { get; set; }

    /// <summary>是否启用（新增默认启用）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>生效起点（UTC，含）</summary>
    public DateTime? EffectiveFrom { get; set; }

    /// <summary>生效终点（UTC，不含）</summary>
    public DateTime? EffectiveTo { get; set; }

    /// <summary>豁免角色标识（逗号分隔）</summary>
    public string? ExemptRoleKeys { get; set; }

    /// <summary>豁免权限标识（逗号分隔）</summary>
    public string? ExemptPerms { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>乐观锁版本号（编辑提交）</summary>
    public int? Version { get; set; }
}

/// <summary>脱敏效果预览入参。</summary>
public class SysSensitiveTermPreviewBo
{
    /// <summary>待预览文本</summary>
    public string? Text { get; set; }
}
