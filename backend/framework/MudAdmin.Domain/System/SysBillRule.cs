using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Numbering;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Domain.System;

/// <summary>
/// 单据编号规则聚合（sys_bill_rule）。
/// 不变量：编码创建后不可改；模板由 <see cref="BillCodeTemplate"/> 校验；唯一规则的模板必须有流水段且无随机段；
/// 已发号后不得修改流水语义（重置周期/起始值/缩小位数/移除流水段）与唯一标志。
/// </summary>
public partial class SysBillRule : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>规则编码长度上限</summary>
    public const int MaxRuleCodeLength = 64;

    /// <summary>规则名称长度上限</summary>
    public const int MaxRuleNameLength = 100;

    /// <summary>分类长度上限</summary>
    public const int MaxCategoryLength = 64;

    /// <summary>时区标识长度上限</summary>
    public const int MaxTimeZoneLength = 64;

    /// <summary>备注长度上限</summary>
    public const int MaxRemarkLength = 500;

    private static readonly Regex CodePattern = GetCodePatternRegex();

    /// <summary>规则主键</summary>
    public long Id { get; set; }

    /// <summary>规则编码（大写，创建后不可改）</summary>
    public string RuleCode { get; set; } = string.Empty;

    /// <summary>规则名称</summary>
    public string RuleName { get; set; } = string.Empty;

    /// <summary>分类（字典 bill_rule_category）</summary>
    public string? Category { get; set; }

    /// <summary>规范化后的模板 JSON</summary>
    public string SegmentsJson { get; set; } = "[]";

    /// <summary>是否要求平台保证唯一（Y/N）</summary>
    public string UniqueFlag { get; set; } = SystemConstants.No;

    /// <summary>IANA 时区；空则取 DisplayOptions</summary>
    public string? TimeZone { get; set; }

    /// <summary>状态（0 正常 / 1 停用）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>选择器排序</summary>
    public int Sort { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否唯一规则（计算属性，映射忽略）</summary>
    public bool IsUnique => UniqueFlag == SystemConstants.Yes;

    /// <summary>是否停用（计算属性，映射忽略）</summary>
    public bool IsDisabled => Status == SystemConstants.Disable;

    /// <summary>解析后的模板（计算属性，映射忽略）</summary>
    public BillCodeTemplate Template => BillCodeTemplate.Parse(SegmentsJson);

    /// <summary>新增规则（聚合工厂：编码归一 + 模板校验 + 唯一性约束）</summary>
    public static SysBillRule Create(string? code, string? name, string? category,
        IReadOnlyList<BillCodeSegment>? segments, string? uniqueFlag, string? timeZone,
        string? status, int sort, string? remark)
    {
        var normalizedCode = NormalizeCode(code);
        var normalizedName = NormalizeName(name);
        var normalizedCategory = NormalizeCategory(category);
        var normalizedUnique = NormalizeFlag(uniqueFlag);
        var normalizedTimeZone = NormalizeTimeZone(timeZone);
        var normalizedStatus = NormalizeStatus(status);
        var template = BillCodeTemplate.Build(segments);
        template.ValidateUnique(normalizedUnique == SystemConstants.Yes);

        return new SysBillRule
        {
            RuleCode = normalizedCode,
            RuleName = normalizedName,
            Category = normalizedCategory,
            SegmentsJson = template.ToJson(),
            UniqueFlag = normalizedUnique,
            TimeZone = normalizedTimeZone,
            Status = normalizedStatus,
            Sort = sort,
            Remark = NormalizeRemark(remark)
        };
    }

    /// <summary>
    /// 修改规则（编码不可改）。<paramref name="hasIssued"/> 为真时禁止修改流水语义与唯一标志（R6）。
    /// </summary>
    public void UpdateDetails(string? name, string? category, IReadOnlyList<BillCodeSegment>? segments,
        string? uniqueFlag, string? timeZone, string? status, int sort, string? remark, bool hasIssued)
    {
        var normalizedName = NormalizeName(name);
        var normalizedCategory = NormalizeCategory(category);
        var normalizedUnique = NormalizeFlag(uniqueFlag);
        var normalizedTimeZone = NormalizeTimeZone(timeZone);
        var normalizedStatus = NormalizeStatus(status);
        var template = BillCodeTemplate.Build(segments);
        template.ValidateUnique(normalizedUnique == SystemConstants.Yes);

        if (hasIssued)
        {
            EnsureIssuedUpdateAllowed(template, normalizedUnique);
        }

        RuleName = normalizedName;
        Category = normalizedCategory;
        SegmentsJson = template.ToJson();
        UniqueFlag = normalizedUnique;
        TimeZone = normalizedTimeZone;
        Status = normalizedStatus;
        Sort = sort;
        Remark = NormalizeRemark(remark);
    }

    /// <summary>启停（幂等）</summary>
    public void ChangeStatus(string? status)
    {
        var normalized = NormalizeStatus(status);
        if (Status == normalized)
        {
            return;
        }
        Status = normalized;
    }

    /// <summary>规则时区 → 系统时区 → UTC</summary>
    public TimeZoneInfo ResolveTimeZone(DisplayOptions display)
    {
        if (!string.IsNullOrWhiteSpace(TimeZone) && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone))
        {
            return zone;
        }
        return display.Resolve();
    }

    /// <summary>编码归一为大写并校验格式</summary>
    public static string NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new DomainException("规则编码不能为空");
        }
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length > MaxRuleCodeLength || !CodePattern.IsMatch(normalized))
        {
            throw new DomainException("规则编码必须以字母开头，仅允许字母/数字/下划线，长度 3–64");
        }
        return normalized;
    }

    private void EnsureIssuedUpdateAllowed(BillCodeTemplate template, string uniqueFlag)
    {
        var current = Template;
        if (template.HasSerial != current.HasSerial)
        {
            throw new DomainException("规则已产生流水号，不能新增或移除流水段");
        }
        if (!string.Equals(UniqueFlag, uniqueFlag, StringComparison.Ordinal))
        {
            throw new DomainException("规则已产生流水号，不能修改唯一标志");
        }
        if (!template.HasSerial)
        {
            return;
        }
        if (template.SerialWidth < current.SerialWidth)
        {
            throw new DomainException("规则已产生流水号，不能缩小流水位数");
        }
        if (template.Start != current.Start || template.Step != current.Step
            || !string.Equals(template.SerialReset, current.SerialReset, StringComparison.Ordinal))
        {
            throw new DomainException("规则已产生流水号，不能修改起始值/步长/重置周期");
        }
    }

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("规则名称不能为空");
        }
        var normalized = name.Trim();
        if (normalized.Length > MaxRuleNameLength)
        {
            throw new DomainException($"规则名称不能超过 {MaxRuleNameLength} 个字符");
        }
        return normalized;
    }

    private static string? NormalizeCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return null;
        }
        var normalized = category.Trim();
        if (normalized.Length > MaxCategoryLength)
        {
            throw new DomainException($"分类不能超过 {MaxCategoryLength} 个字符");
        }
        return normalized;
    }

    private static string NormalizeFlag(string? uniqueFlag)
    {
        if (string.IsNullOrWhiteSpace(uniqueFlag))
        {
            return SystemConstants.No;
        }
        var normalized = uniqueFlag.Trim().ToUpperInvariant();
        if (normalized is not (SystemConstants.Yes or SystemConstants.No))
        {
            throw new DomainException("唯一标志只能是 Y/N");
        }
        return normalized;
    }

    private static string NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return SystemConstants.Normal;
        }
        var normalized = status.Trim();
        if (normalized is not (SystemConstants.Normal or SystemConstants.Disable))
        {
            throw new DomainException("规则状态只能是 0（正常）或 1（停用）");
        }
        return normalized;
    }

    private static string? NormalizeTimeZone(string? timeZone)
    {
        if (string.IsNullOrWhiteSpace(timeZone))
        {
            return null;
        }
        var normalized = timeZone.Trim();
        if (normalized.Length > MaxTimeZoneLength || !TimeZoneInfo.TryFindSystemTimeZoneById(normalized, out _))
        {
            throw new DomainException("时区标识非法");
        }
        return normalized;
    }

    private static string? NormalizeRemark(string? remark)
    {
        if (string.IsNullOrWhiteSpace(remark))
        {
            return null;
        }
        var normalized = remark.Trim();
        if (normalized.Length > MaxRemarkLength)
        {
            throw new DomainException($"备注不能超过 {MaxRemarkLength} 个字符");
        }
        return normalized;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{2,63}$", RegexOptions.Compiled)]
    private static partial Regex GetCodePatternRegex();
}
