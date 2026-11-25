using System.Globalization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 设计器读侧：流程定义回显、流程图、办理人选择与回显、节点扩展属性、表单回显与任务表单加载。
/// </summary>
internal static class DesignerDefaults
{
    public static string? FormatTime(DateTime? time)
        => time?.ToString(DateUtils.DateTimePattern, CultureInfo.InvariantCulture);

    /// <summary>表单表头 + 版本行 → 设计器视图（Version/FormContent 取传入版本；IsPublish 始终为表头状态，HasDraft 标识传入版本是否为草稿）</summary>
    public static FlowFormVo MapForm(FlowForm form, FlowFormVersionRecord? version) => new()
    {
        Id = form.Id,
        FormCode = form.FormCode,
        FormName = form.FormName,
        Version = version is null ? null : FlowFormVersion.Format(version.Version),
        IsPublish = form.IsPublish,
        HasDraft = version?.IsDraft() ?? false,
        FormType = form.FormType,
        CategoryId = form.CategoryId,
        FormPath = form.FormPath,
        FormContent = version?.FormContent,
        Ext = form.Ext,
        CreateTime = form.CreateTime,
        UpdateTime = form.UpdateTime ?? version?.UpdateTime
    };

    /// <summary>扁平节点 → 多根树（父节点不在集合中的作为根）</summary>
    public static List<TreeVo> BuildTree(IReadOnlyList<(string Id, string? Name, string? ParentId)> rows)
    {
        var nodes = rows.Select(row => new TreeVo { Id = row.Id, Name = row.Name, ParentId = row.ParentId }).ToList();
        var byId = nodes.ToDictionary(node => node.Id!, node => node);
        var roots = new List<TreeVo>();
        foreach (var node in nodes)
        {
            if (node.ParentId is not null && byId.TryGetValue(node.ParentId, out var parent)
                && !ReferenceEquals(parent, node))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }
        return roots;
    }
}
