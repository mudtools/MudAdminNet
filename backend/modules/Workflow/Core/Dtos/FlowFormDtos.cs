using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程表单（对应源 warm-flow Form 实体；表单库/设计器/运行时共用同一视图）</summary>
public class FlowFormVo
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>表单编码</summary>
    public string? FormCode { get; set; }

    /// <summary>表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>表单版本</summary>
    public string? Version { get; set; }

    /// <summary>是否发布（0未发布 1已发布 9失效；表头生命周期状态）</summary>
    public int IsPublish { get; set; }

    /// <summary>是否存在未发布草稿版本（Version/FormContent 取工作版本时标识其状态）</summary>
    public bool HasDraft { get; set; }

    /// <summary>表单类型（0内置表单 1业务表单）</summary>
    public int FormType { get; set; }

    /// <summary>表单分类id</summary>
    public long? CategoryId { get; set; }

    /// <summary>业务表单路由（内置表单为空）</summary>
    public string? FormPath { get; set; }

    /// <summary>内置表单内容</summary>
    public string? FormContent { get; set; }

    /// <summary>表单扩展</summary>
    public string? Ext { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>被多少个活流程定义引用（列表"引用数"列；定义级或节点级绑定）</summary>
    public int ReferenceCount { get; set; }

    /// <summary>
    /// 发起上下文（仅可发起流程详情填充）：与本次返回的表单内容同源。
    /// 表单库接口为 null，序列化时忽略，不改变既有响应。
    /// </summary>
    public StartableFormContextVo? StartContext { get; set; }
}

/// <summary>发起上下文：详情返回的表单内容对应的修订号、精确版本与字段权限</summary>
public class StartableFormContextVo
{
    /// <summary>设计修订号（提交时作为 expectedRevision）</summary>
    public string DesignRevision { get; set; } = string.Empty;

    /// <summary>流程绑定的精确表单版本 id</summary>
    public long FormVersionId { get; set; }

    /// <summary>申请节点字段权限（键为字段路径）；未配置时为 null</summary>
    public Dictionary<string, string>? FieldPermissions { get; set; }
}

/// <summary>表单版本历史行（同一表头的全部版本，详情页版本列表）</summary>
public class FlowFormVersionVo
{
    /// <summary>版本行主键（flow_form_version.id）</summary>
    public long Id { get; set; }

    /// <summary>版本号（v1/v2/...）</summary>
    public string? Version { get; set; }

    /// <summary>表单名称（表头名称）</summary>
    public string? FormName { get; set; }

    /// <summary>发布状态（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>被多少个活流程定义引用（与表头同口径）</summary>
    public int ReferenceCount { get; set; }

    /// <summary>发布时间</summary>
    public DateTime? PublishedAt { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
}

/// <summary>表单引用清单（定义级/节点级绑定 + 实例数）</summary>
public class FlowFormReferencesVo
{
    /// <summary>是否被已发布/已失效定义引用</summary>
    public bool HasPublishedReference { get; set; }

    /// <summary>是否已有实例使用</summary>
    public bool HasInstanceReference { get; set; }

    /// <summary>引用该表单的全部实例数</summary>
    public int InstanceCount { get; set; }

    /// <summary>引用该表单的流程定义</summary>
    public List<FlowFormReferenceDefinitionVo> Definitions { get; set; } = [];
}

/// <summary>单个引用定义（NodeCodes 非空表示来自节点级绑定）</summary>
public class FlowFormReferenceDefinitionVo
{
    public long DefinitionId { get; set; }

    public string? FlowCode { get; set; }

    public string? FlowName { get; set; }

    public string? Version { get; set; }

    /// <summary>定义发布态（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>绑定该表单的节点编码</summary>
    public List<string> NodeCodes { get; set; } = [];
}

/// <summary>表单新增/修改入参（版本号由服务端在表头内递增，新增固定从 v1 开始）</summary>
public class FlowFormBo
{
    /// <summary>主键（修改时必填）</summary>
    public long? Id { get; set; }

    /// <summary>表单编码</summary>
    public string? FormCode { get; set; }

    /// <summary>表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>表单类型（0内置表单 1业务表单）</summary>
    public int? FormType { get; set; }

    /// <summary>表单分类id</summary>
    public long? CategoryId { get; set; }

    /// <summary>业务表单路由</summary>
    public string? FormPath { get; set; }

    /// <summary>内置表单内容（仅草稿可写）</summary>
    public string? FormContent { get; set; }

    /// <summary>表单扩展</summary>
    public string? Ext { get; set; }
}

/// <summary>表单分页查询条件</summary>
public class FlowFormQueryBo
{
    /// <summary>表单名称（模糊）</summary>
    public string? FormName { get; set; }

    /// <summary>表单编码（模糊）</summary>
    public string? FormCode { get; set; }

    /// <summary>表单类型（0内置 1业务）</summary>
    public int? FormType { get; set; }

    /// <summary>发布状态（0未发布 1已发布 9失效）</summary>
    public int? IsPublish { get; set; }

    /// <summary>表单分类id（含后代分类筛选）</summary>
    public long? CategoryId { get; set; }

    /// <summary>关键词（表单名称/编码模糊匹配）</summary>
    public string? Keyword { get; set; }
}

/// <summary>表单内容保存入参（对应源 FlowDto 的 id + formContent）</summary>
public class FlowFormContentBo
{
    /// <summary>表单主键</summary>
    public long? Id { get; set; }

    /// <summary>表单内容（包装后的 rule JSON）</summary>
    public string? FormContent { get; set; }
}

/// <summary>可发起的在线表单流程</summary>
public class StartableDefinitionVo
{
    /// <summary>流程定义 id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程名称</summary>
    public string? FlowName { get; set; }

    /// <summary>流程分类 id</summary>
    public string? Category { get; set; }

    /// <summary>流程分类名称（翻译回填）</summary>
    [Translation(WorkflowConstants.CategoryIdToName, Mapper = nameof(Category))]
    public string? CategoryName { get; set; }

    /// <summary>发起页图标（Iconify 名称，如 mdi:file-word-outline；为空时前端回退默认图标）</summary>
    public string? Icon { get; set; }

    /// <summary>发起页主题色（#RRGGBB）</summary>
    public string? Color { get; set; }

    /// <summary>发起页说明</summary>
    public string? Description { get; set; }

    /// <summary>流程定义版本</summary>
    public string? Version { get; set; }

    /// <summary>绑定在线表单 id；业务表单为空</summary>
    public long? FormId { get; set; }

    /// <summary>表单类型（0内置表单 1业务表单）</summary>
    public int FormType { get; set; }

    /// <summary>业务表单路由；在线表单为空</summary>
    public string? FormPath { get; set; }

    /// <summary>流程绑定的精确表单版本 id</summary>
    public long FormVersionId { get; set; }

    /// <summary>结构化表单绑定</summary>
    public WorkflowFormBindingDto? FormBinding { get; set; }

    /// <summary>发起页加载到的设计修订号</summary>
    public string? DesignRevision { get; set; }

    /// <summary>绑定表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>申请节点字段权限（键为字段路径，值与 node.ext 一致）；未配置时为 null</summary>
    public Dictionary<string, string>? FieldPermissions { get; set; }

    /// <summary>近 90 天发起次数（当前用户，服务端聚合）</summary>
    public int UsageCount { get; set; }

    /// <summary>近 90 天最近一次发起时间（当前用户；无记录时为 null）</summary>
    public DateTime? LastStartAt { get; set; }
}

/// <summary>在线表单发起入参</summary>
public class OnlineFormStartBo
{
    /// <summary>流程定义 id</summary>
    public long? DefinitionId { get; set; }

    /// <summary>发起页加载到的设计修订号</summary>
    public string? ExpectedRevision { get; set; }

    /// <summary>业务标题（实例列表展示）</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>表单数据</summary>
    public Dictionary<string, object?>? FormData { get; set; }

    /// <summary>附件 id</summary>
    public string? FileId { get; set; }

    /// <summary>抄送人</summary>
    public List<FlowCopyUserBo>? FlowCopyList { get; set; }
}
