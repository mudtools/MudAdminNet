namespace RuoYi.Modules.Workflow.Dtos;

/// <summary>设计器配置（对应源 WarmFlowVo：框架类型 + 需要透传的 token 头名）</summary>
public class WarmFlowConfigVo
{
    /// <summary>框架类型（设计器据此显示表达式选项；.NET 端沿用 SPRING_BOOT 以启用 default/spel）</summary>
    public string? Framework { get; set; } = "SPRING_BOOT";

    /// <summary>token 头名列表（设计器 iframe 请求时按此附加）</summary>
    public IReadOnlyList<string> TokenNameList { get; set; } = [];
}

/// <summary>设计器-办理人列表查询参数（对应源 HandlerQuery）</summary>
public class HandlerQueryBo
{
    /// <summary>权限编码（账号/权限字符/岗位编码/表达式）</summary>
    public string? HandlerCode { get; set; }

    /// <summary>权限名称（昵称/角色名/岗位名/备注）</summary>
    public string? HandlerName { get; set; }

    /// <summary>办理人类型（用户/角色/部门/岗位/SpEL表达式）</summary>
    public string? HandlerType { get; set; }

    /// <summary>左侧树分组主键（部门 id）</summary>
    public string? GroupId { get; set; }

    /// <summary>页码</summary>
    public int? PageNum { get; set; }

    /// <summary>每页条数</summary>
    public int? PageSize { get; set; }
}

/// <summary>设计器-分页（对应源 FlowPage：total/rows）</summary>
public class FlowPageVo<T>
{
    /// <summary>总记录数</summary>
    public long Total { get; set; }

    /// <summary>列表数据</summary>
    public IReadOnlyList<T> Rows { get; set; } = [];
}

/// <summary>设计器-办理人条目（对应源 HandlerAuth）</summary>
public class HandlerAuthVo
{
    /// <summary>入库主键（用户为纯 id，角色/部门/岗位带前缀）</summary>
    public string? StorageId { get; set; }

    /// <summary>权限编码</summary>
    public string? HandlerCode { get; set; }

    /// <summary>权限名称</summary>
    public string? HandlerName { get; set; }

    /// <summary>权限分组名称（部门名，缺省"默认分组"）</summary>
    public string? GroupName { get; set; }

    /// <summary>创建时间</summary>
    public string? CreateTime { get; set; }

    /// <summary>所属部门 id（内部用于回填分组名称，不参与响应序列化）</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long? GroupId { get; set; }
}

/// <summary>设计器-树节点（对应源 Tree：id/name/parentId/children）</summary>
public class TreeVo
{
    /// <summary>节点 ID</summary>
    public string? Id { get; set; }

    /// <summary>节点名称</summary>
    public string? Name { get; set; }

    /// <summary>父节点 ID</summary>
    public string? ParentId { get; set; }

    /// <summary>子节点</summary>
    public List<TreeVo> Children { get; set; } = [];
}

/// <summary>设计器-办理人选择结果（对应源 HandlerSelectVo）</summary>
public class HandlerSelectVo
{
    /// <summary>办理人分页列表</summary>
    public FlowPageVo<HandlerAuthVo> HandlerAuths { get; set; } = new();

    /// <summary>左侧部门树</summary>
    public IReadOnlyList<TreeVo> TreeSelections { get; set; } = [];
}

/// <summary>设计器-办理人名称回显（对应源 HandlerFeedBackVo）</summary>
public class HandlerFeedBackVo(string storageId, string? handlerName)
{
    /// <summary>入库主键</summary>
    public string StorageId { get; } = storageId;

    /// <summary>权限名称（未命中为 null）</summary>
    public string? HandlerName { get; } = handlerName;
}

/// <summary>设计器-下拉字典项（对应源 Dict）</summary>
public class DictVo
{
    /// <summary>标签</summary>
    public string? Label { get; set; }

    /// <summary>值</summary>
    public string? Value { get; set; }

    /// <summary>子项</summary>
    public List<DictVo>? ChildList { get; set; }
}

/// <summary>设计器-节点扩展属性页签（对应源 NodeExt）</summary>
public class NodeExtVo
{
    /// <summary>唯一编码</summary>
    public string? Code { get; set; }

    /// <summary>页签名称</summary>
    public string? Name { get; set; }

    /// <summary>描述</summary>
    public string? Desc { get; set; }

    /// <summary>页签类型（1基础设置 2新页签）</summary>
    public int Type { get; set; }

    /// <summary>扩展项</summary>
    public List<ChildNodeVo> Childs { get; set; } = [];
}

/// <summary>设计器-节点扩展项（对应源 NodeExt.ChildNode）</summary>
public class ChildNodeVo
{
    /// <summary>唯一编码</summary>
    public string? Code { get; set; }

    /// <summary>描述</summary>
    public string? Desc { get; set; }

    /// <summary>标签名称</summary>
    public string? Label { get; set; }

    /// <summary>控件类型（1输入框 2文本域 3下拉框 4选择框 5用户选择器）</summary>
    public int Type { get; set; }

    /// <summary>是否必填</summary>
    public bool Must { get; set; }

    /// <summary>是否多选</summary>
    public bool Multiple { get; set; }

    /// <summary>字典项</summary>
    public List<DictItemVo>? Dict { get; set; }
}

/// <summary>设计器-扩展项字典条目（对应源 NodeExt.DictItem）</summary>
public class DictItemVo(string label, string value, bool selected)
{
    /// <summary>标签</summary>
    public string Label { get; } = label;

    /// <summary>值</summary>
    public string Value { get; } = value;

    /// <summary>是否默认选中</summary>
    public bool Selected { get; } = selected;
}

/// <summary>设计器-监听器下拉项（对应源 ListenerVo）</summary>
public class ListenerVo
{
    /// <summary>监听器类型（start/assignment/finish/create…）</summary>
    public string? Type { get; set; }

    /// <summary>监听器路径</summary>
    public string? Path { get; set; }

    /// <summary>描述</summary>
    public string? Description { get; set; }
}

/// <summary>设计器-流程表单（对应源 warm-flow Form 实体）</summary>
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
}

/// <summary>设计器-表单内容保存入参（对应源 FlowDto 的 id + formContent）</summary>
public class FlowFormContentBo
{
    /// <summary>表单主键</summary>
    public long? Id { get; set; }

    /// <summary>表单内容</summary>
    public string? FormContent { get; set; }
}

/// <summary>设计器-表单执行视图（对应源 FlowDto：form + data）</summary>
public class FlowExecuteVo
{
    /// <summary>表单定义（节点/定义未启用自定义表单时为 null）</summary>
    public FlowFormVo? Form { get; set; }

    /// <summary>表单数据（流程变量中的 formData，原样返回）</summary>
    public object? Data { get; set; }

    /// <summary>当前节点种类（approval/cc/recipient/automation）</summary>
    public string? NodeKind { get; set; }

    /// <summary>字段级权限（字段键 → hidden/readonly/editable；未配置为空）</summary>
    public IReadOnlyDictionary<string, string>? FieldPermissions { get; set; }
}
