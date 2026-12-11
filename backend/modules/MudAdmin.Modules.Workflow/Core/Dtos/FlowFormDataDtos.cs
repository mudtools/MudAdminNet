namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>单据列表行（flow_form_data 投影 + 实例状态派生，无冗余状态列）</summary>
public class FlowFormDataVo
{
    /// <summary>单据主键</summary>
    public long Id { get; set; }

    /// <summary>表单主键</summary>
    public long FormId { get; set; }

    /// <summary>表单编码</summary>
    public string? FormCode { get; set; }

    /// <summary>表单版本（发起时固化）</summary>
    public string? FormVersion { get; set; }

    /// <summary>流程定义主键</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程实例主键</summary>
    public long InstanceId { get; set; }

    /// <summary>业务单号（{form_code}-{雪花}）</summary>
    public string BusinessId { get; set; } = string.Empty;

    /// <summary>单据标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>表单数据（当前全量 JSON，动态列取值来源）</summary>
    public object? Data { get; set; }

    /// <summary>流程状态（由 flow_instance.flow_status 派生）</summary>
    public string? Status { get; set; }

    /// <summary>当前节点名称（由实例快照派生）</summary>
    public string? NodeName { get; set; }

    /// <summary>创建人 id</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建人昵称</summary>
    public string? CreateByName { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>单据分页查询条件</summary>
public class FlowFormDataQueryBo
{
    /// <summary>关键词（业务单号/单据标题模糊匹配）</summary>
    public string? Keyword { get; set; }

    /// <summary>业务单号（模糊）</summary>
    public string? BusinessId { get; set; }

    /// <summary>单据标题（模糊）</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>流程状态（按实例状态精确匹配）</summary>
    public string? Status { get; set; }

    /// <summary>提交人id集合</summary>
    public long[]? CreateByIds { get; set; }

    /// <summary>创建时间起（含）</summary>
    public DateTime? BeginTime { get; set; }

    /// <summary>创建时间止（含）</summary>
    public DateTime? EndTime { get; set; }
}

/// <summary>单据详情（含表单内容供只读渲染；变更记录由 R2-05 独立端点提供）</summary>
public class FlowFormDataDetailVo
{
    /// <summary>单据主键</summary>
    public long Id { get; set; }

    /// <summary>表单主键</summary>
    public long FormId { get; set; }

    /// <summary>表单编码</summary>
    public string? FormCode { get; set; }

    /// <summary>表单版本（发起时固化）</summary>
    public string? FormVersion { get; set; }

    /// <summary>流程定义主键</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程实例主键</summary>
    public long InstanceId { get; set; }

    /// <summary>业务单号</summary>
    public string BusinessId { get; set; } = string.Empty;

    /// <summary>单据标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>流程状态（由实例派生）</summary>
    public string? Status { get; set; }

    /// <summary>当前节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>创建人 id</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建人昵称</summary>
    public string? CreateByName { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>表单数据（当前全量 JSON）</summary>
    public object? Data { get; set; }

    /// <summary>单据归属的表单（含内容，供只读渲染）</summary>
    public FlowFormVo? Form { get; set; }
}

/// <summary>单据统计概览（数量 + 按实例状态分布）</summary>
public class FlowFormDataStatisticsVo
{
    /// <summary>可见单据总数（数据权限范围内）</summary>
    public long Total { get; set; }

    /// <summary>按流程状态分布</summary>
    public List<FlowFormDataStatusCountVo> Statuses { get; set; } = [];
}

/// <summary>单个流程状态的单据数</summary>
public class FlowFormDataStatusCountVo
{
    /// <summary>流程状态（wf_business_status 字典值）</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>单据数</summary>
    public long Count { get; set; }
}

/// <summary>单据导出结果：动态表头 + 已格式化单元格（交由 IExcelExporter.ExportDynamicAsync 写出）</summary>
public sealed class FlowFormDataExportVo
{
    /// <summary>表头（固定列 + 表单字段列 + 固定尾列）</summary>
    public IReadOnlyList<string> Headers { get; init; } = [];

    /// <summary>数据行（每行列数、顺序与 Headers 一致）</summary>
    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; init; } = [];
}
