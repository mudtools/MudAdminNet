namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程表单（flow_form，对应源 warm-flow <c>Form</c> + <c>FormServiceImpl</c>）。
/// 语义：<c>form_type=0</c> 内置表单（内容存 <see cref="FormContent"/>）、<c>form_type=1</c> 外挂表单（地址存
/// <see cref="FormPath"/>）；<c>is_publish=1</c> 才出现在设计器"已发布表单"下拉；已发布表单不允许直接改内容
/// （源端 <c>saveContent</c> 的 FORM_ALREADY_PUBLISH 断言）。
/// 表由本仓库 <c>db/warm-flow/flow_form_mysql.sql</c> 提供（warm-flow 上游标注为开发中的扩展表）。
/// </summary>
public class FlowForm : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>表单类型：内置表单（form_content）</summary>
    public const int TYPE_INTERNAL = 0;

    /// <summary>表单类型：外挂表单（form_path）</summary>
    public const int TYPE_EXTERNAL = 1;

    /// <summary>发布状态：已发布（源 PublishStatus.PUBLISHED）</summary>
    public const int PUBLISHED = 1;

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

    /// <summary>外挂表单路径（form_type=1 时有效）</summary>
    public string? FormPath { get; set; }

    /// <summary>内置表单内容（form_type=0 时有效）</summary>
    public string? FormContent { get; set; }

    /// <summary>表单扩展（业务自定义）</summary>
    public string? Ext { get; set; }

    /// <summary>保存表单内容（源 saveContent：已发布表单不可改，语义与源端异常文案一致）</summary>
    public void SaveContent(string? formContent)
    {
        if (IsPublish == PUBLISHED)
        {
            throw new DomainException("表单已发布，不能修改表单内容");
        }
        FormContent = formContent;
        UpdateTime = DateTime.Now;
    }
}

/// <summary>表单判定规则（源 <c>FlowCons.FORM_CUSTOM_Y</c>：节点/定义的自定义表单标记）</summary>
public static class WorkflowFormRules
{
    /// <summary>自定义表单标记（Y 表示使用 form_path 指向的库内表单）</summary>
    public const string FORM_CUSTOM_Y = "Y";

    /// <summary>
    /// 解析某节点的实际表单 id（源 <c>TaskServiceImpl.load</c>）：
    /// 节点自定义表单优先，节点未设置时回落到定义级自定义表单；未启用返回 null。
    /// </summary>
    public static long? ResolveFormId(string? nodeFormCustom, string? nodeFormPath,
        string? definitionFormCustom, string? definitionFormPath)
    {
        if (string.Equals(nodeFormCustom, FORM_CUSTOM_Y, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(nodeFormPath, out var nodeFormId) && nodeFormId > 0)
        {
            return nodeFormId;
        }
        if (string.IsNullOrEmpty(nodeFormCustom)
            && string.Equals(definitionFormCustom, FORM_CUSTOM_Y, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(definitionFormPath, out var definitionFormId) && definitionFormId > 0)
        {
            return definitionFormId;
        }
        return null;
    }
}
