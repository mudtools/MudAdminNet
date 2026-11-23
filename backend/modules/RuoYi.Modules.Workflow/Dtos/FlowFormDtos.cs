namespace RuoYi.Modules.Workflow.Dtos;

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
