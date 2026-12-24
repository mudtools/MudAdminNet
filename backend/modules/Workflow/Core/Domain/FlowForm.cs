using System.Text.RegularExpressions;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程表单表头（flow_form）。
/// 一表一义：表头只承载编码/名称/分类/类型与生命周期，表单结构在 <see cref="FlowFormVersionRecord"/>（flow_form_version）；
/// 同一编码只有一行表头，版本通过 flow_form_version 递增，<see cref="CurrentVersionId"/> 固定"当前发布版本"。
/// <c>form_type=0</c> 内置表单（结构存版本 schema）、<c>form_type=1</c> 业务表单（路由存 <see cref="FormPath"/>）。
/// 生命周期：草稿(0) → 已发布(1) → 已失效(9)；表头只在"无发布版本"时可整表删除。
/// 表由 FreeSql CodeFirst 按显式映射自动同步创建（warm-flow 上游标注为开发中的扩展表）。
/// </summary>
public partial class FlowForm : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>表单编码合法字符（字母开头，字母/数字/下划线）</summary>
    private static readonly Regex CodePattern = GetCodePattern();

    /// <summary>表单类型：内置表单（结构存 flow_form_version.form_content）</summary>
    public const int TypeInternal = 0;

    /// <summary>表单类型：业务表单（业务页面路由存 form_path）</summary>
    public const int TypeBusiness = 1;

    /// <summary>发布状态：草稿（尚未发布任何版本）</summary>
    public const int Draft = WorkflowPublishStatus.Unpublished;

    /// <summary>发布状态：已发布（存在当前发布版本）</summary>
    public const int Published = WorkflowPublishStatus.Published;

    /// <summary>发布状态：已失效（源 PublishStatus.EXPIRED）</summary>
    public const int Invalid = WorkflowPublishStatus.Expired;

    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>表单编码（全表唯一）</summary>
    public string? FormCode { get; set; }

    /// <summary>表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>是否发布（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>表单类型（0内置表单 1业务表单）</summary>
    public int FormType { get; set; }

    /// <summary>表单分类id（flow_form_category.category_id；空表示未分类）</summary>
    public long? CategoryId { get; set; }

    /// <summary>业务表单路由（form_type=1 时有效）</summary>
    public string? FormPath { get; set; }

    /// <summary>当前发布版本（flow_form_version.id；草稿/失效时保留最后发布版本以便历史渲染）</summary>
    public long? CurrentVersionId { get; set; }

    /// <summary>表单扩展（业务自定义）</summary>
    public string? Ext { get; set; }

    /// <summary>从未发布（可整表删除）</summary>
    public bool IsDraft() => IsPublish == Draft;

    /// <summary>创建草稿表头（表单编码/名称/类型不变量统一在此校验）</summary>
    public static FlowForm Create(string formCode, string formName, int formType,
        string? formPath, string? ext, long? categoryId = null)
    {
        var form = new FlowForm
        {
            FormCode = formCode?.Trim(),
            FormName = formName?.Trim(),
            IsPublish = Draft,
            FormType = formType,
            CategoryId = categoryId,
            Ext = ext
        };
        form.ApplyBasicInfo(form.FormName, formType, formPath, ext);
        return form;
    }

    /// <summary>修改表头基础信息（名称/类型/路径/扩展/分类；已失效不可改）</summary>
    public void UpdateBasicInfo(string? formName, int formType, string? formPath, string? ext, long? categoryId = null)
    {
        if (IsPublish == Invalid)
        {
            throw new DomainException("表单已失效，不能修改表单内容");
        }
        ApplyBasicInfo(formName, formType, formPath, ext);
        CategoryId = categoryId;
    }

    /// <summary>
    /// 发布指定版本：表头切为已发布并固定当前版本（调用方负责版本行状态与内容校验）。
    /// 已发布表头发布新版本时仅切换 CurrentVersionId，旧发布版本由仓储在同一事务置为失效。
    /// </summary>
    public void MarkPublished(long versionId)
    {
        if (IsPublish == Invalid)
        {
            throw new DomainException("表单已失效，不能发布");
        }
        CurrentVersionId = versionId;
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
        if (formType is not (TypeInternal or TypeBusiness))
        {
            throw new DomainException("不支持的表单类型");
        }

        var path = formPath?.Trim();
        if (formType == TypeInternal && !string.IsNullOrEmpty(path))
        {
            throw new DomainException("内置表单不能设置表单路径");
        }
        if (formType == TypeBusiness && string.IsNullOrWhiteSpace(path))
        {
            throw new DomainException("业务表单路径不能为空");
        }
        if (path is { Length: > 100 })
        {
            throw new DomainException("表单路径长度不能超过100个字符");
        }

        FormName = name;
        FormType = formType;
        FormPath = formType == TypeBusiness ? path : null;
        Ext = ext;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.Compiled)]
    private static partial Regex GetCodePattern();
}

/// <summary>表单判定规则（源 <c>FlowCons.FORM_CUSTOM_Y</c>：节点/定义的自定义表单标记）</summary>
public static class WorkflowFormRules
{
    /// <summary>自定义表单标记（Y 表示使用 form_path 指向的库内表单）</summary>
    public const string FormCustomY = "Y";

    /// <summary>非自定义表单标记（N 表示 form_path 为业务组件路由，且阻断向定义级回落）</summary>
    public const string FormCustomN = "N";
}
