using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>预检处理器，不创建或更新任何定义与表单数据。</summary>
public sealed class ValidateDesignerDefinitionQueryHandler(
    IFlowFormRepository forms,
    WorkflowDesignerValidationService semanticValidator,
    WorkflowSubProcessGraphValidator subProcessGraph,
    IEnumerable<IRemoteOptionSource> remoteSources)
    : IQueryHandler<ValidateDesignerDefinitionQuery, DesignerValidationVo>
{
    private readonly IRemoteOptionSource[] _remoteSources = remoteSources.ToArray();

    public async ValueTask<DesignerValidationVo> Handle(ValidateDesignerDefinitionQuery query, CancellationToken cancellationToken)
    {
        var body = query.Body;
        var issues = new List<WorkflowValidationIssue>();
        var (definition, nodes, skips) = FlowDefinitionJson.ToEntities(body.Definition);
        IReadOnlyList<WorkflowFieldDescriptor>? previewFields = null;
        try
        {
            FlowDefinitionRules.Structure(definition, nodes, skips);
            FlowDefinitionRules.EnsureSerialGatewaysHaveDefaultBranch(nodes, skips);
            WorkflowNodeTimeout.EnsureNodesValid(nodes);
            var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
            var applyNodeCode = FlowDefinitionRules.ResolveApplyNodeCode(nodes, skips);
            foreach (var nodeName in FlowDefinitionRules.FindNodesMissingAssignee(nodes, applyNodeCode))
            {
                issues.Add(WorkflowValidationIssue.Error($"节点 [{nodeName}] 未配置办理人"));
            }

            switch (body.Form.Mode.Trim().ToUpperInvariant())
            {
                case "ONLINE":
                    var hasSchema = !string.IsNullOrWhiteSpace(body.Form.Schema);
                    var formId = ParseId(body.Form.FormId, "表单id");
                    var versionId = ParseId(body.Form.FormVersionId, "表单版本id");
                    if (formId is null && versionId is not null)
                    {
                        throw new DomainException("新增在线表单不能指定表单版本");
                    }
                    if (formId is null && !hasSchema)
                    {
                        throw new DomainException("新增在线表单必须提供表单结构");
                    }
                    if (formId is { } existingFormId)
                    {
                        var form = await forms.GetAsync(existingFormId, cancellationToken);
                        if (form is null || form.FormType != FlowForm.TypeInternal)
                        {
                            throw new DomainException("绑定的在线表单不存在");
                        }
                        var version = versionId is { } exactVersionId
                            ? await forms.GetVersionAsync(exactVersionId, cancellationToken)
                            : await forms.GetWorkingVersionAsync(existingFormId, cancellationToken);
                        if (version is null || version.FormId != existingFormId)
                        {
                            throw new DomainException("绑定的在线表单或精确版本不存在");
                        }
                        if (!hasSchema)
                        {
                            WorkflowFormContentHash.EnsureExpected(body.Form.ExpectedFormContentHash, version.FormContent);
                        }
                        versionId = version.Id;
                    }
                    if (hasSchema)
                    {
                        WorkflowFormRuleValidator.ValidateSchema(body.Form.Schema,
                            RemoteOptionSources.Registered(_remoteSources));
                        previewFields = WorkflowFormFieldDescriptorBuilder.Build(body.Form.Schema);
                    }
                    // 新表单尚未落库，预检使用正占位绑定；字段目录来自内存 Schema，不会回查该占位版本。
                    applyNode.FormBinding = WorkflowFormBinding.Online(formId ?? 1, versionId ?? 1).ToStorageJson();
                    WorkflowBusinessFormDescriptorValidator.Remove(applyNode);
                    break;
                case "BUSINESS":
                    if (string.IsNullOrWhiteSpace(body.Form.Route))
                    {
                        throw new DomainException("业务表单必须指定路由");
                    }
                    if (body.Form.Descriptor is not { } descriptor)
                    {
                        throw new DomainException("业务表单必须提供字段描述符");
                    }
                    applyNode.FormBinding = WorkflowFormBinding.Business(body.Form.Route).ToStorageJson();
                    WorkflowBusinessFormDescriptorValidator.Apply(applyNode, descriptor, body.Form.Route);
                    break;
                case "NONE":
                    applyNode.FormBinding = null;
                    WorkflowBusinessFormDescriptorValidator.Remove(applyNode);
                    break;
                default:
                    throw new DomainException("表单模式必须为 online、business 或 none");
            }

            WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
            await subProcessGraph.ValidateAsync(definition, nodes, cancellationToken);
            issues.AddRange(await semanticValidator.ValidateAsync(nodes, skips, previewFields, cancellationToken));
        }
        catch (DomainException ex)
        {
            issues.Add(WorkflowValidationIssue.Error(ex.Message));
        }

        return new DesignerValidationVo
        {
            Valid = issues.Count == 0,
            Issues = issues.Select(issue => new FlowIssueVo
            {
                Level = issue.Level,
                Message = issue.Message,
                StepId = issue.StepId,
                BranchId = issue.BranchId,
                Field = issue.Field
            }).ToList()
        };
    }

    private static long? ParseId(string? value, string label)
    {
        if (value is null)
        {
            return null;
        }
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : throw new DomainException($"{label}必须是正整数");
    }
}