using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 设计器读取定义 Handler（源 queryDef）：id 为空返回草稿（MIMIC + 非自定义表单），
/// 存在时返回定义 + 节点 + skipList，并附流程分类树供分类选择。
/// </summary>
public sealed class GetDesignerDefinitionQueryHandler(
    IFreeSql fsql,
    IFlowFormRepository forms,
    IFlowFormCategoryRepository formCategories)
    : IQueryHandler<GetDesignerDefinitionQuery, DefJson>
{
    public async ValueTask<DefJson> Handle(GetDesignerDefinitionQuery query, CancellationToken cancellationToken)
    {
        DefJson defJson;
        if (query.Id is not { } id)
        {
            defJson = new DefJson
            {
                ModelValue = WorkflowConstants.DesignerModelMimic,
                IsPublish = WorkflowPublishStatus.Unpublished,
                DefinitionStatus = WorkflowPublishStatus.Unpublished,
                CanEdit = true,
                DesignRevision = "0"
            };
        }
        else
        {
            var definition = await fsql.Select<FlowDefinition>()
                                 .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
                                 .FirstAsync(cancellationToken)
                             ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

            var nodes = await fsql.Select<FlowNode>()
                .Where(a => a.DefinitionId == id && (a.DelFlag == null || a.DelFlag != "1"))
                .OrderBy(a => a.Id)
                .ToListAsync(cancellationToken);
            var skips = await fsql.Select<FlowSkip>()
                .Where(a => a.DefinitionId == id && (a.DelFlag == null || a.DelFlag != "1"))
                .OrderBy(a => a.Id)
                .ToListAsync(cancellationToken);

            defJson = FlowDefinitionJson.FromEntities(definition, nodes, skips);
            var binding = WorkflowFormBinding.ResolveForStart(WorkflowPath.ResolveApplyNode(nodes, skips));
            if (binding.IsOnline && binding.FormId is { } formId && binding.FormVersionId is { } versionId)
            {
                var form = await forms.GetAsync(formId, cancellationToken);
                var version = await forms.GetVersionAsync(versionId, cancellationToken);
                if (form is not null && version is not null && version.FormId == form.Id)
                {
                    defJson.FormDesign = WorkflowFormDesignMapper.Map(form, version);
                }
            }
        }

        var categories = await fsql.Select<FlowCategory>()
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .ToListAsync(a => new { a.CategoryId, a.CategoryName, a.ParentId }, cancellationToken);
        defJson.CategoryList = DesignerDefaults.BuildTree(categories
            .Select(item => (item.CategoryId.ToString(CultureInfo.InvariantCulture), (string?)item.CategoryName,
                (string?)item.ParentId.ToString(CultureInfo.InvariantCulture)))
            .ToList());
        // 已发布内置表单供设计器"在线表单"下拉；按表单分类分组（未分类表单挂根）
        var publishedForms = await forms.GetPublishedAsync(cancellationToken);
        var formCategoryRows = await formCategories.GetAllAsync(cancellationToken);
        var categoryIds = formCategoryRows.Select(category => category.CategoryId.ToString(CultureInfo.InvariantCulture))
            .ToHashSet(StringComparer.Ordinal);
        var formNodes = publishedForms.Select(form =>
        {
            var categoryId = form.CategoryId?.ToString(CultureInfo.InvariantCulture);
            return new TreeVo
            {
                Id = form.Id.ToString(CultureInfo.InvariantCulture),
                Name = form.FormName ?? form.FormCode,
                ParentId = categoryId is not null && categoryIds.Contains(categoryId) ? categoryId : "0"
            };
        }).ToList();
        defJson.FormPathList = DesignerDefaults.BuildTree(
            formCategoryRows
                .Select(category => (
                    category.CategoryId.ToString(CultureInfo.InvariantCulture),
                    (string?)category.CategoryName,
                    (string?)category.ParentId.ToString(CultureInfo.InvariantCulture)))
                .Concat(formNodes.Select(node => (node.Id!, node.Name, (string?)(node.ParentId ?? "0"))))
                .ToList());

        return defJson;
    }
}
