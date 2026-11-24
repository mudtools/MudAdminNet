using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>单据规则视图对象（列表/详情共用；Example 为服务端试算的示例值，不占号）</summary>
public class SysBillRuleVo
{
    /// <summary>规则ID</summary>
    public long Id { get; set; }

    /// <summary>规则编码</summary>
    public string? RuleCode { get; set; }

    /// <summary>规则名称</summary>
    public string? RuleName { get; set; }

    /// <summary>分类（字典 bill_rule_category）</summary>
    public string? Category { get; set; }

    /// <summary>模板分段</summary>
    public List<BillCodeSegment> Segments { get; set; } = [];

    /// <summary>是否要求唯一（Y/N）</summary>
    public string? UniqueFlag { get; set; }

    /// <summary>IANA 时区</summary>
    public string? TimeZone { get; set; }

    /// <summary>状态（0 正常 / 1 停用）</summary>
    public string? Status { get; set; }

    /// <summary>排序</summary>
    public int Sort { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>示例值（字段段以 [变量] 占位）</summary>
    public string? Example { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>乐观锁版本号</summary>
    public int? Version { get; set; }
}

/// <summary>单据规则业务对象（列表筛选 + 新增/修改表单）</summary>
public class SysBillRuleBo
{
    /// <summary>规则ID（修改必填）</summary>
    public long? Id { get; set; }

    /// <summary>规则编码（新增必填；修改时忽略）</summary>
    public string? RuleCode { get; set; }

    /// <summary>规则名称</summary>
    public string? RuleName { get; set; }

    /// <summary>分类</summary>
    public string? Category { get; set; }

    /// <summary>模板分段</summary>
    public List<BillCodeSegment>? Segments { get; set; }

    /// <summary>是否要求唯一（Y/N）</summary>
    public string? UniqueFlag { get; set; }

    /// <summary>IANA 时区</summary>
    public string? TimeZone { get; set; }

    /// <summary>状态（0 正常 / 1 停用）</summary>
    public string? Status { get; set; }

    /// <summary>排序</summary>
    public int? Sort { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>乐观锁版本号（修改必填）</summary>
    public int? Version { get; set; }

    /// <summary>关键字（编码/名称/分类模糊）</summary>
    public string? Keyword { get; set; }
}

/// <summary>规则选择器条目</summary>
public class SysBillRuleOptionVo
{
    /// <summary>规则ID</summary>
    public long Id { get; set; }

    /// <summary>规则编码</summary>
    public string? RuleCode { get; set; }

    /// <summary>规则名称</summary>
    public string? RuleName { get; set; }

    /// <summary>分类</summary>
    public string? Category { get; set; }

    /// <summary>示例值</summary>
    public string? Example { get; set; }

    /// <summary>状态</summary>
    public string? Status { get; set; }
}

/// <summary>计数器视图</summary>
public class SysBillRuleSequenceVo
{
    /// <summary>规则ID</summary>
    public long RuleId { get; set; }

    /// <summary>规则编码</summary>
    public string? RuleCode { get; set; }

    /// <summary>规则名称</summary>
    public string? RuleName { get; set; }

    /// <summary>流水位数</summary>
    public int SerialWidth { get; set; }

    /// <summary>起始值</summary>
    public long Start { get; set; }

    /// <summary>步长</summary>
    public long Step { get; set; }

    /// <summary>最后已发出的流水值</summary>
    public long CurrentValue { get; set; }

    /// <summary>最后发号周期键</summary>
    public string? CurrentPeriod { get; set; }

    /// <summary>上限</summary>
    public long MaxSerial { get; set; }

    /// <summary>最后发号时间</summary>
    public DateTime? LastIssuedTime { get; set; }
}

/// <summary>预览入参</summary>
public class BillCodePreviewBo
{
    /// <summary>规则编码</summary>
    public string? RuleCode { get; set; }

    /// <summary>字段段示例值</summary>
    public Dictionary<string, string?>? Variables { get; set; }
}

/// <summary>预览出参</summary>
public class BillCodePreviewVo
{
    /// <summary>示例编号（不占号）</summary>
    public string? Code { get; set; }

    /// <summary>规则编码</summary>
    public string? RuleCode { get; set; }

    /// <summary>周期键</summary>
    public string? Period { get; set; }

    /// <summary>预计流水值</summary>
    public long? Serial { get; set; }

    /// <summary>缺失的变量名</summary>
    public List<string> MissingVariables { get; set; } = [];
}

/// <summary>重置计数器入参（原因必填，落操作日志）</summary>
public class SysBillRuleResetBo
{
    /// <summary>规则ID</summary>
    public long? Id { get; set; }

    /// <summary>重置原因</summary>
    public string? Reason { get; set; }
}

/// <summary>规则导出模型</summary>
public class SysBillRuleExportVo
{
    /// <summary>规则编码</summary>
    [ExcelColumn("规则编码", Order = 1)]
    public string? RuleCode { get; set; }

    /// <summary>规则名称</summary>
    [ExcelColumn("规则名称", Order = 2)]
    public string? RuleName { get; set; }

    /// <summary>分类</summary>
    [ExcelColumn("分类", Order = 3)]
    public string? Category { get; set; }

    /// <summary>示例值</summary>
    [ExcelColumn("示例值", Order = 4)]
    public string? Example { get; set; }

    /// <summary>唯一</summary>
    [ExcelColumn("要求唯一", Order = 5, ReadConverterExp = "Y=是,N=否")]
    public string? UniqueFlag { get; set; }

    /// <summary>时区</summary>
    [ExcelColumn("时区", Order = 6)]
    public string? TimeZone { get; set; }

    /// <summary>状态</summary>
    [ExcelColumn("状态", Order = 7, DictType = "sys_normal_disable")]
    public string? Status { get; set; }

    /// <summary>排序</summary>
    [ExcelColumn("排序", Order = 8)]
    public int Sort { get; set; }

    /// <summary>备注</summary>
    [ExcelColumn("备注", Order = 9)]
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 10)]
    public DateTime? CreateTime { get; set; }
}
