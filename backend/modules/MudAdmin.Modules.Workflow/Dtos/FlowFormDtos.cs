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

    /// <summary>是否发布（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>表单类型（0内置表单 1外挂表单）</summary>
    public int FormType { get; set; }

    /// <summary>表单分类id</summary>
    public long? CategoryId { get; set; }

    /// <summary>外挂表单路径</summary>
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
}

/// <summary>表单版本历史行（同一编码的全部版本，详情页版本列表）</summary>
public class FlowFormVersionVo
{
    /// <summary>表单主键</summary>
    public long Id { get; set; }

    /// <summary>版本号</summary>
    public string? Version { get; set; }

    /// <summary>表单名称（同编码版本可各自改名）</summary>
    public string? FormName { get; set; }

    /// <summary>发布状态（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>被多少个活流程定义引用</summary>
    public int ReferenceCount { get; set; }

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

/// <summary>表单新增/修改入参（版本号由服务端在复制时生成，新增时可显式指定）</summary>
public class FlowFormBo
{
    /// <summary>主键（修改时必填）</summary>
    public long? Id { get; set; }

    /// <summary>表单编码</summary>
    public string? FormCode { get; set; }

    /// <summary>表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>表单版本（留空默认 v1）</summary>
    public string? Version { get; set; }

    /// <summary>表单类型（0内置表单 1外挂表单）</summary>
    public int? FormType { get; set; }

    /// <summary>表单分类id</summary>
    public long? CategoryId { get; set; }

    /// <summary>外挂表单路径</summary>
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

    /// <summary>表单类型（0内置 1外挂）</summary>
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

/// <summary>表单字段元数据（设计器字段权限下拉来源）</summary>
public class FlowFormFieldVo
{
    /// <summary>字段键（rule.field）</summary>
    public string? Field { get; set; }

    /// <summary>字段标题</summary>
    public string? Title { get; set; }

    /// <summary>控件类型</summary>
    public string? Type { get; set; }

    /// <summary>字段路径（子表单为 parent.child）</summary>
    public string? Path { get; set; }

    /// <summary>服务端托管字段（单据编号）：值由发起/办理流程生成，客户端不可编辑</summary>
    public bool ServerOwned { get; set; }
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

    /// <summary>流程定义版本</summary>
    public string? Version { get; set; }

    /// <summary>绑定表单 id</summary>
    public long FormId { get; set; }

    /// <summary>绑定表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>表单分类 id（发起中心分组）</summary>
    public long? FormCategoryId { get; set; }

    /// <summary>表单分类名称</summary>
    public string? FormCategoryName { get; set; }

    /// <summary>申请节点字段权限（键为字段路径，值与 node.ext 一致）；未配置时为 null</summary>
    public Dictionary<string, string>? FieldPermissions { get; set; }
}

/// <summary>表单版本升级影响面预览（源表单 → 同编码已发布目标版本）</summary>
public class FlowFormUpgradePreviewVo
{
    /// <summary>源表单主键</summary>
    public long FormId { get; set; }

    /// <summary>表单编码</summary>
    public string? FormCode { get; set; }

    /// <summary>表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>源表单版本</summary>
    public string? Version { get; set; }

    /// <summary>源表单发布状态（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>同编码的已发布内置目标版本（不含当前表单）</summary>
    public List<FlowFormUpgradeTargetVo> Targets { get; set; } = [];

    /// <summary>引用当前表单、可改绑的流程定义</summary>
    public List<FlowFormUpgradeDefinitionVo> Definitions { get; set; } = [];
}

/// <summary>升级目标版本（同编码已发布表单）</summary>
public class FlowFormUpgradeTargetVo
{
    public long Id { get; set; }

    public string? Version { get; set; }

    public string? FormName { get; set; }

    public DateTime? UpdateTime { get; set; }
}

/// <summary>升级影响面中的单个引用定义</summary>
public class FlowFormUpgradeDefinitionVo
{
    public long DefinitionId { get; set; }

    public string? FlowCode { get; set; }

    public string? FlowName { get; set; }

    public string? Version { get; set; }

    public int IsPublish { get; set; }

    /// <summary>该定义已产生的实例数</summary>
    public int InstanceCount { get; set; }

    /// <summary>绑定该表单的节点编码（空表示定义级绑定）</summary>
    public List<string> NodeCodes { get; set; } = [];

    /// <summary>处理方式：copy=复制新版本后改绑，inplace=原地改绑</summary>
    public string Strategy { get; set; } = FlowFormUpgradeStrategies.InPlace;
}

/// <summary>版本升级处理方式</summary>
public static class FlowFormUpgradeStrategies
{
    /// <summary>已有实例：复制定义新版本并改绑，旧实例继续用旧定义/旧表单</summary>
    public const string Copy = "copy";

    /// <summary>无实例：直接改绑原定义</summary>
    public const string InPlace = "inplace";
}

/// <summary>版本升级执行入参</summary>
public class FlowFormUpgradeApplyBo
{
    /// <summary>目标表单主键（同编码的已发布版本）</summary>
    public long? TargetFormId { get; set; }
}

/// <summary>版本升级执行结果</summary>
public class FlowFormUpgradeApplyVo
{
    public List<FlowFormUpgradeResultVo> Results { get; set; } = [];
}

/// <summary>单个定义的升级结果（copy 时 DefinitionId 为新版本主键，草稿待发布）</summary>
public class FlowFormUpgradeResultVo
{
    public long SourceDefinitionId { get; set; }

    public long DefinitionId { get; set; }

    public string? FlowCode { get; set; }

    public string? FlowName { get; set; }

    public string? Version { get; set; }

    /// <summary>处理方式：copy / inplace</summary>
    public string Mode { get; set; } = FlowFormUpgradeStrategies.InPlace;

    public int InstanceCount { get; set; }

    public int IsPublish { get; set; }
}

/// <summary>在线表单发起入参</summary>
public class OnlineFormStartBo
{
    /// <summary>流程定义 id</summary>
    public long? DefinitionId { get; set; }

    /// <summary>业务标题（实例列表展示）</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>表单数据</summary>
    public Dictionary<string, object?>? FormData { get; set; }

    /// <summary>附件 id</summary>
    public string? FileId { get; set; }

    /// <summary>抄送人</summary>
    public List<FlowCopyUserBo>? FlowCopyList { get; set; }
}
