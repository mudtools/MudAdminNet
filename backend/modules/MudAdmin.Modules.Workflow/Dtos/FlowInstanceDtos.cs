using System.Text.Json.Serialization;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程实例视图（对应源 FlowInstanceVo；状态名/分类名/申请人姓名经翻译回填）</summary>
public class FlowInstanceVo
{
    /// <summary>流程实例ID</summary>
    public long Id { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>删除标记</summary>
    public string? DelFlag { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程定义名称</summary>
    public string? FlowName { get; set; }

    /// <summary>流程定义编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>业务id</summary>
    public string? BusinessId { get; set; }

    /// <summary>当前节点类型</summary>
    public int NodeType { get; set; }

    /// <summary>当前节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>当前节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>流程变量（json 字符串）</summary>
    public string? Variable { get; set; }

    /// <summary>流程状态（draft/waiting/back/cancel/finish/invalid/termination）</summary>
    public string? FlowStatus { get; set; }

    /// <summary>流程状态名称（字典 wf_business_status）</summary>
    [Translation(TranslationType.DictLabel, Mapper = nameof(FlowStatus), DictType = "wf_business_status")]
    public string? FlowStatusName { get; set; }

    /// <summary>流程激活状态（0挂起 1激活）</summary>
    public int ActivityStatus { get; set; }

    /// <summary>审批表单是否自定义（Y是 N否）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径</summary>
    public string? FormPath { get; set; }

    /// <summary>在线表单名称（仅定义级绑定且 FormPath 为 flow_form.id 时回填）</summary>
    public string? FormName { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext { get; set; }

    /// <summary>流程定义版本</summary>
    public string? Version { get; set; }

    /// <summary>发起人 id</summary>
    public long? CreateBy { get; set; }

    /// <summary>发起人姓名（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(CreateBy))]
    public string? CreateByName { get; set; }

    /// <summary>流程分类id</summary>
    public string? Category { get; set; }

    /// <summary>流程分类名称（翻译回填）</summary>
    [Translation(Domain.WorkflowConstants.CategoryIdToName, Mapper = nameof(Category))]
    public string? CategoryName { get; set; }

    /// <summary>业务编码</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>当前待办任务 id 集合（仅运行态实例有值；催办按此投递站内信）</summary>
    public IReadOnlyList<long>? CurrentTaskIds { get; set; }

    /// <summary>绑定快照原文（读模型内部回填 FormCustom/FormPath，不对外输出）</summary>
    [JsonIgnore]
    public string? FormBindingSnapshot { get; set; }
}

/// <summary>流程实例查询条件（对应源 FlowInstanceBo）</summary>
public class FlowInstanceBo
{
    /// <summary>流程定义名称</summary>
    public string? FlowName { get; set; }

    /// <summary>流程定义编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>业务id</summary>
    public string? BusinessId { get; set; }

    /// <summary>流程分类id</summary>
    public string? Category { get; set; }

    /// <summary>当前节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>申请人id集合</summary>
    public long[]? CreateByIds { get; set; }

    /// <summary>在线表单 id（定义级 FormPath 精确匹配；与列表「表单」列同口径）</summary>
    public string? FormPath { get; set; }

    /// <summary>关键词（实例标题/业务号/流程名称/流程编码模糊匹配）</summary>
    public string? Keyword { get; set; }
}

/// <summary>实例列表「表单」筛选选项（已绑定到流程定义的在线表单去重）</summary>
public class FlowFormOptionVo
{
    /// <summary>表单 id（flow_form.id 的字符串形式，与查询条件 FormPath 同值域）</summary>
    public string? FormPath { get; set; }

    /// <summary>表单名称</summary>
    public string? FormName { get; set; }
}

/// <summary>流程实例导出视图（Excel 列；表单名按定义级绑定回填，申请人回填昵称）</summary>
public class FlowInstanceExportVo
{
    [ExcelColumn("流程名称", Order = 1)]
    public string? FlowName { get; set; }

    [ExcelColumn("任务名称", Order = 2)]
    public string? NodeName { get; set; }

    [ExcelColumn("流程编码", Order = 3)]
    public string? FlowCode { get; set; }

    [ExcelColumn("表单", Order = 4)]
    public string? FormName { get; set; }

    [ExcelColumn("申请人", Order = 5)]
    public string? CreateByName { get; set; }

    [ExcelColumn("版本号", Order = 6)]
    public string? Version { get; set; }

    [ExcelColumn("流程状态", Order = 7, DictType = "wf_business_status")]
    public string? FlowStatus { get; set; }

    [ExcelColumn("业务标题", Order = 8)]
    public string? BusinessTitle { get; set; }

    [ExcelColumn("创建时间", Order = 9, DateFormat = "yyyy-MM-dd HH:mm:ss")]
    public DateTime? CreateTime { get; set; }
}

/// <summary>流程办理轨迹（对应源 flowHisTaskList 的 Map：list + instanceId）</summary>
public class FlowHisTaskTimelineVo
{
    /// <summary>轨迹列表（运行中任务在前，历史任务在后）</summary>
    public IReadOnlyList<FlowHisTaskVo> List { get; set; } = [];

    /// <summary>流程实例id</summary>
    public long InstanceId { get; set; }
}

/// <summary>流程变量（对应源 instanceVariable 的 Map：variableList + variable）</summary>
public class InstanceVariableVo
{
    /// <summary>变量明细</summary>
    public IReadOnlyList<InstanceVariableItemVo> VariableList { get; set; } = [];

    /// <summary>变量原文（json 字符串）</summary>
    public string? Variable { get; set; }
}

/// <summary>流程变量明细项（key/value）</summary>
public class InstanceVariableItemVo
{
    /// <summary>变量名</summary>
    public string? Key { get; set; }

    /// <summary>变量值（json 原始值）</summary>
    public object? Value { get; set; }
}

/// <summary>实例版本迁移入参：把在途待办迁移到同一流程编码的另一个已发布版本</summary>
public class FlowMigrateBo
{
    /// <summary>流程实例 id</summary>
    public long? InstanceId { get; set; }

    /// <summary>目标版本定义 id（同 flowCode 的已发布版本）</summary>
    public long? TargetDefinitionId { get; set; }

    /// <summary>节点映射（key=当前待办节点编码，value=目标版本节点编码；缺省按同编码映射）</summary>
    public Dictionary<string, string>? NodeMapping { get; set; }

    /// <summary>迁移说明（写入操作日志）</summary>
    public string? Message { get; set; }
}

/// <summary>实例版本迁移选项：当前待办节点 + 可迁移的已发布版本及其审批节点</summary>
public class FlowMigrateInfoVo
{
    /// <summary>流程实例 id</summary>
    public long InstanceId { get; set; }

    /// <summary>当前定义 id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>当前定义版本</summary>
    public string? DefinitionVersion { get; set; }

    /// <summary>当前待办节点（映射源）</summary>
    public List<FlowMigrateNodeVo> Nodes { get; set; } = [];

    /// <summary>可迁移的目标版本</summary>
    public List<FlowMigrateVersionVo> Versions { get; set; } = [];
}

/// <summary>迁移节点（编码 + 名称）</summary>
public class FlowMigrateNodeVo
{
    /// <summary>节点编码</summary>
    public string NodeCode { get; set; } = string.Empty;

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }
}

/// <summary>可迁移版本及其可选落点节点</summary>
public class FlowMigrateVersionVo
{
    /// <summary>定义 id</summary>
    public long DefinitionId { get; set; }

    /// <summary>版本号</summary>
    public string? Version { get; set; }

    /// <summary>流程名称</summary>
    public string? FlowName { get; set; }

    /// <summary>可映射的审批/办理节点</summary>
    public List<FlowMigrateNodeVo> Nodes { get; set; } = [];
}
