using System.Text.RegularExpressions;

namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程表单（flow_form，对应源 warm-flow <c>Form</c> + <c>FormServiceImpl</c>）。
/// 语义：<c>form_type=0</c> 内置表单（内容存 <see cref="FormContent"/>）、<c>form_type=1</c> 外挂表单（地址存
/// <see cref="FormPath"/>）；<c>is_publish=1</c> 才出现在设计器"已发布表单"下拉；已发布表单不允许直接改内容
/// （源端 <c>saveContent</c> 的 FORM_ALREADY_PUBLISH 断言）。
/// 生命周期：草稿(0) → 已发布(1) → 已失效(9)；仅草稿可改基础信息与内容、可删除，其余状态只能复制新版本。
/// 表由 FreeSql CodeFirst 按显式映射自动同步创建（warm-flow 上游标注为开发中的扩展表）。
/// </summary>
public class FlowForm : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>表单编码合法字符（字母开头，字母/数字/下划线）</summary>
    private static readonly Regex CodePattern = new("^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.Compiled);

    /// <summary>表单类型：内置表单（form_content）</summary>
    public const int TypeInternal = 0;

    /// <summary>表单类型：外挂表单（form_path）</summary>
    public const int TypeExternal = 1;

    /// <summary>发布状态：草稿（源 PublishStatus.UNPUBLISHED，与 <see cref="WorkflowPublishStatus.Unpublished"/> 同值）</summary>
    public const int Draft = WorkflowPublishStatus.Unpublished;

    /// <summary>发布状态：已发布（源 PublishStatus.PUBLISHED）</summary>
    public const int Published = WorkflowPublishStatus.Published;

    /// <summary>发布状态：已失效（源 PublishStatus.EXPIRED）</summary>
    public const int Invalid = WorkflowPublishStatus.Expired;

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

    /// <summary>仅草稿可删除（已发布/已失效需保留历史展示）</summary>
    public bool IsDraft() => IsPublish == Draft;

    /// <summary>创建草稿表单（表单编码/名称/类型不变量统一在此校验）</summary>
    public static FlowForm Create(string formCode, string formName, int formType,
        string? formPath, string? ext, string version = "v1")
    {
        var form = new FlowForm
        {
            FormCode = formCode?.Trim(),
            FormName = formName?.Trim(),
            Version = string.IsNullOrWhiteSpace(version) ? "v1" : version.Trim(),
            IsPublish = Draft,
            FormType = formType,
            Ext = ext
        };
        form.ApplyBasicInfo(form.FormName, formType, formPath, ext);
        return form;
    }

    /// <summary>修改基础信息（仅草稿；已发布/已失效需复制新版本）</summary>
    public void UpdateBasicInfo(string? formName, int formType, string? formPath, string? ext)
    {
        EnsureDraft("表单已发布，不能修改表单内容");
        ApplyBasicInfo(formName, formType, formPath, ext);
    }

    /// <summary>保存表单内容（源 saveContent：非草稿不可改，语义与源端异常文案一致）</summary>
    public void SaveContent(string? formContent)
    {
        EnsureDraft(IsPublish == Published ? "表单已发布，不能修改表单内容" : "表单已失效，不能修改表单内容");
        FormContent = formContent;
    }

    /// <summary>发布：仅草稿可调用；内置表单必须有内容，外挂表单必须有路径</summary>
    public void Publish()
    {
        if (IsPublish != Draft)
        {
            throw new DomainException(IsPublish == Published ? "表单已发布，不能重复发布" : "表单已失效，不能发布");
        }
        if (FormType == TypeInternal && string.IsNullOrWhiteSpace(FormContent))
        {
            throw new DomainException("表单内容为空，不能发布");
        }
        if (FormType == TypeExternal && string.IsNullOrWhiteSpace(FormPath))
        {
            throw new DomainException("外挂表单路径为空，不能发布");
        }
        IsPublish = Published;
    }

    /// <summary>失效：仅已发布可调用（引用保护由应用层判定）</summary>
    public void Invalidate()
    {
        if (IsPublish != Published)
        {
            throw new DomainException("仅已发布的表单可以失效");
        }
        IsPublish = Invalid;
    }

    /// <summary>复制为指定版本的新草稿（源端表单版本管理：复制内容，名称追加“副本”）</summary>
    public FlowForm CopyAsNewVersion(string version, string? formName = null)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new DomainException("表单版本不能为空");
        }
        return new FlowForm
        {
            FormCode = FormCode,
            FormName = string.IsNullOrWhiteSpace(formName) ? $"{FormName}副本" : formName.Trim(),
            Version = version.Trim(),
            IsPublish = Draft,
            FormType = FormType,
            FormPath = FormPath,
            FormContent = FormContent,
            Ext = Ext
        };
    }

    /// <summary>基础信息写入（含类型与路径的组合不变量）</summary>
    private void ApplyBasicInfo(string? formName, int formType, string? formPath, string? ext)
    {
        var name = formName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("表单名称不能为空");
        }
        if (name.Length > 100)
        {
            throw new DomainException("表单名称长度不能超过100个字符");
        }
        if (string.IsNullOrWhiteSpace(FormCode) || !CodePattern.IsMatch(FormCode))
        {
            throw new DomainException("表单编码必须以字母开头，且只包含字母、数字、下划线，长度不超过40");
        }
        if (formType is not (TypeInternal or TypeExternal))
        {
            throw new DomainException("不支持的表单类型");
        }

        var path = formPath?.Trim();
        if (formType == TypeInternal && !string.IsNullOrEmpty(path))
        {
            throw new DomainException("内置表单不能设置表单路径");
        }
        if (formType == TypeExternal && string.IsNullOrWhiteSpace(path))
        {
            throw new DomainException("外挂表单路径不能为空");
        }
        if (path is { Length: > 100 })
        {
            throw new DomainException("表单路径长度不能超过100个字符");
        }

        FormName = name;
        FormType = formType;
        FormPath = formType == TypeExternal ? path : null;
        Ext = ext;
    }

    private void EnsureDraft(string message)
    {
        if (IsPublish != Draft)
        {
            throw new DomainException(message);
        }
    }
}

/// <summary>表单判定规则（源 <c>FlowCons.FORM_CUSTOM_Y</c>：节点/定义的自定义表单标记）</summary>
public static class WorkflowFormRules
{
    /// <summary>自定义表单标记（Y 表示使用 form_path 指向的库内表单）</summary>
    public const string FormCustomY = "Y";

    /// <summary>
    /// 解析某节点的实际表单 id（源 <c>TaskServiceImpl.load</c>）：
    /// 节点自定义表单优先，节点未设置时回落到定义级自定义表单；未启用返回 null。
    /// </summary>
    public static long? ResolveFormId(string? nodeFormCustom, string? nodeFormPath,
        string? definitionFormCustom, string? definitionFormPath)
    {
        if (string.Equals(nodeFormCustom, FormCustomY, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(nodeFormPath, out var nodeFormId) && nodeFormId > 0)
        {
            return nodeFormId;
        }
        if (string.IsNullOrEmpty(nodeFormCustom)
            && string.Equals(definitionFormCustom, FormCustomY, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(definitionFormPath, out var definitionFormId) && definitionFormId > 0)
        {
            return definitionFormId;
        }
        return null;
    }
}
