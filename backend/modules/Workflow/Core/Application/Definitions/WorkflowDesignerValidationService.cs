using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Conditions;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain.Conditions;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>保存与发布共用的定义语义校验；在线表单始终按节点精确版本读取。</summary>
public sealed class WorkflowDesignerValidationService(
    IFlowFormRepository forms,
    WorkflowConditionValidator conditions)
    : IWorkflowDefinitionSemanticValidator
{
    public Task<IReadOnlyList<WorkflowValidationIssue>> ValidateAsync(IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, CancellationToken ct = default)
        => ValidateAsync(nodes, skips, null, ct);

    public async Task<IReadOnlyList<WorkflowValidationIssue>> ValidateAsync(IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, IReadOnlyList<WorkflowFieldDescriptor>? onlinePreviewFields,
        CancellationToken ct = default)
    {
        var issues = new List<WorkflowValidationIssue>();
        var descriptors = new Dictionary<long, IReadOnlyList<WorkflowFieldDescriptor>>();
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var defaultBinding = WorkflowFormBinding.ResolveForStart(applyNode);
        var businessFields = ResolveBusinessFields(applyNode, defaultBinding, issues);
        foreach (var node in nodes)
        {
            var binding = WorkflowFormBinding.ResolveForNode(node, defaultBinding);
            var outgoing = skips.Where(skip => string.Equals(skip.NowNodeCode, node.NodeCode, StringComparison.Ordinal))
                .ToList();
            foreach (var skip in outgoing)
            {
                await ValidateConditionAsync(node, binding, skip.SkipCondition, skip.NextNodeCode, issues,
                    descriptors, businessFields, onlinePreviewFields, ct);
            }
            if (WorkflowDecisionConfig.Parse(node) is { } decision)
            {
                foreach (var rule in decision.Rules)
                {
                    await ValidateConditionAsync(node, binding, rule.When, rule.Target, issues, descriptors,
                        businessFields, onlinePreviewFields, ct);
                }
            }

            await ValidateAssigneeFieldsAsync(node, binding, issues, descriptors, businessFields,
                onlinePreviewFields, ct);

            var raw = WorkflowNodeEventConfig.ReadExt(node.Ext)
                .GetValueOrDefault(WorkflowFormFieldPermissionConfig.ExtCode);
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }
            if (!binding.IsOnline || binding.FormId is not { } formId || binding.FormVersionId is not { } versionId)
            {
                issues.Add(WorkflowValidationIssue.Error($"节点 [{node.DisplayName}] 配置了字段权限，但未绑定在线表单",
                    node.NodeCode, field: WorkflowFormFieldPermissionConfig.ExtCode));
                continue;
            }
            var fields = onlinePreviewFields;
            if (fields is null && !await TryLoadDescriptorsAsync(formId, versionId, descriptors, issues, node.NodeCode, ct))
            {
                continue;
            }
            foreach (var error in WorkflowFormFieldPermissionConfig.Validate(raw, fields ?? descriptors[versionId]))
            {
                issues.Add(WorkflowValidationIssue.Error($"节点 [{node.DisplayName}] 字段权限配置非法：{error}",
                    node.NodeCode, field: WorkflowFormFieldPermissionConfig.ExtCode));
            }
        }
        return issues;
    }

    public async Task EnsureValidAsync(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        CancellationToken ct = default)
    {
        var issues = await ValidateAsync(nodes, skips, null, ct);
        if (issues.Count > 0)
        {
            throw new DomainException($"流程定义校验失败：{string.Join("；", issues.Select(issue => issue.Message))}");
        }
    }

    private async Task ValidateConditionAsync(FlowNode node, WorkflowFormBinding binding, string? condition,
        string branchId, List<WorkflowValidationIssue> issues,
        Dictionary<long, IReadOnlyList<WorkflowFieldDescriptor>> descriptors,
        IReadOnlyList<WorkflowFieldDescriptor> businessFields,
        IReadOnlyList<WorkflowFieldDescriptor>? onlinePreviewFields, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return;
        }
        IReadOnlyList<WorkflowFieldDescriptor> boundFields = [];
        if (binding.IsOnline && binding.FormId is { } boundFormId && binding.FormVersionId is { } boundVersionId)
        {
            if (onlinePreviewFields is not null)
            {
                boundFields = onlinePreviewFields;
            }
            else
            {
                if (!await TryLoadDescriptorsAsync(boundFormId, boundVersionId, descriptors, issues, node.NodeCode, ct))
                {
                    return;
                }
                boundFields = descriptors[boundVersionId];
            }
        }
        else if (binding.IsBusiness)
        {
            boundFields = businessFields;
        }
        else if (ReferencesFormData(condition))
        {
            issues.Add(WorkflowValidationIssue.Error($"节点 [{node.DisplayName}] 的条件引用了表单字段，但未绑定可校验的表单",
                node.NodeCode, branchId, "condition"));
            return;
        }
        issues.AddRange(await conditions.ValidateAsync(condition, boundFields, node.NodeCode, branchId, ct));
    }

    /// <summary>表单人员/部门办理人：字段必须存在于绑定表单且值类型匹配，避免运行期才失败</summary>
    private async Task ValidateAssigneeFieldsAsync(FlowNode node, WorkflowFormBinding binding,
        List<WorkflowValidationIssue> issues,
        Dictionary<long, IReadOnlyList<WorkflowFieldDescriptor>> descriptors,
        IReadOnlyList<WorkflowFieldDescriptor> businessFields,
        IReadOnlyList<WorkflowFieldDescriptor>? onlinePreviewFields, CancellationToken ct)
    {
        var formAssignees = WorkflowAssigneeStorage.Split(node.PermissionFlag ?? "")
            .Select(WorkflowAssigneeStorage.Parse)
            .Where(parsed => parsed is
            {
                Type: WorkflowAssigneeType.FormUser or WorkflowAssigneeType.FormDept
            })
            .Select(parsed => parsed!.Value)
            .ToList();
        if (formAssignees.Count == 0)
        {
            return;
        }

        IReadOnlyList<WorkflowFieldDescriptor> boundFields;
        if (binding.IsOnline && binding.FormId is { } formId && binding.FormVersionId is { } versionId)
        {
            if (onlinePreviewFields is not null)
            {
                boundFields = onlinePreviewFields;
            }
            else
            {
                if (!await TryLoadDescriptorsAsync(formId, versionId, descriptors, issues, node.NodeCode, ct))
                {
                    return;
                }
                boundFields = descriptors[versionId];
            }
        }
        else if (binding.IsBusiness)
        {
            boundFields = businessFields;
        }
        else
        {
            issues.Add(WorkflowValidationIssue.Error(
                $"节点 [{node.DisplayName}] 的办理人引用了表单字段，但未绑定可校验的表单",
                node.NodeCode, field: WorkflowFormFieldPermissionConfig.ExtCode));
            return;
        }

        foreach (var (type, key) in formAssignees)
        {
            if (!WorkflowConditionPath.TryParseFormData(key, out var location))
            {
                continue; // 路径语法由 WorkflowAssigneeStorage.Validate 统一拦截
            }
            var expected = type == WorkflowAssigneeType.FormUser
                ? WorkflowFieldValueTypes.User
                : WorkflowFieldValueTypes.Dept;
            var label = type == WorkflowAssigneeType.FormUser ? "人员" : "部门";
            var descriptor = boundFields.FirstOrDefault(field =>
                string.Equals(field.Path, location.SchemaPath, StringComparison.Ordinal));
            if (descriptor is null)
            {
                issues.Add(WorkflowValidationIssue.Error(
                    $"节点 [{node.DisplayName}] 的办理人表单{label}字段[{key}]未在绑定表单中声明",
                    node.NodeCode, field: key));
                continue;
            }
            if (!string.Equals(descriptor.ValueType, expected, StringComparison.Ordinal))
            {
                issues.Add(WorkflowValidationIssue.Error(
                    $"节点 [{node.DisplayName}] 的办理人表单{label}字段[{key}]类型为 [{descriptor.ValueType}]，需要 {expected} 类型字段",
                    node.NodeCode, field: key));
            }
        }
    }

    private async Task<bool> TryLoadDescriptorsAsync(long formId, long versionId,
        Dictionary<long, IReadOnlyList<WorkflowFieldDescriptor>> descriptors, List<WorkflowValidationIssue> issues,
        string? stepId, CancellationToken ct)
    {
        if (descriptors.ContainsKey(versionId))
        {
            return true;
        }
        var form = await forms.GetAsync(formId, ct);
        if (form is null)
        {
            issues.Add(WorkflowValidationIssue.Error("节点绑定的表单不存在", stepId, field: "formBinding"));
            return false;
        }
        if (form.FormType != FlowForm.TypeInternal)
        {
            issues.Add(WorkflowValidationIssue.Error("节点绑定的是业务表单，条件语义校验只支持内置表单",
                stepId, field: "formBinding"));
            return false;
        }
        var version = await forms.GetVersionAsync(versionId, ct);
        if (version is null || version.FormId != form.Id || string.IsNullOrWhiteSpace(version.FormContent))
        {
            issues.Add(WorkflowValidationIssue.Error("节点绑定的精确表单版本不存在或没有可用结构", stepId,
                field: "formBinding"));
            return false;
        }
        descriptors[versionId] = WorkflowFormFieldDescriptorBuilder.Build(version.FormContent);
        return true;
    }

    private static IReadOnlyList<WorkflowFieldDescriptor> ResolveBusinessFields(FlowNode applyNode,
        WorkflowFormBinding binding, List<WorkflowValidationIssue> issues)
    {
        if (!binding.IsBusiness)
        {
            return [];
        }
        var raw = WorkflowBusinessFormDescriptorValidator.Read(applyNode);
        try
        {
            return WorkflowBusinessFormDescriptorValidator.ValidateStored(raw, binding.Route!);
        }
        catch (DomainException ex)
        {
            issues.Add(WorkflowValidationIssue.Error($"业务表单描述符非法：{ex.Message}", applyNode.NodeCode,
                field: WorkflowBusinessFormDescriptorValidator.ExtCode));
            return [];
        }
    }

    private static bool ReferencesFormData(string condition)
    {
        if (WorkflowConditionAst.IsEnvelope(condition))
        {
            return AstReferencesFormData(WorkflowConditionAst.Parse(condition));
        }
        var separator = condition.IndexOf("@@", StringComparison.Ordinal);
        if (separator < 0)
        {
            return ExpressionReferencesFormData(condition);
        }
        var body = condition[(separator + 2)..];
        var split = body.IndexOf('|');
        if (split > 0)
        {
            return WorkflowConditionPath.TryParse(body[..split].Trim().TrimStart('#', '$'), out var path)
                   && string.Equals(path.Root, WorkflowConditionPath.FormDataRoot, StringComparison.Ordinal);
        }
        return ExpressionReferencesFormData(body);
    }

    private static bool ExpressionReferencesFormData(string expression)
        => WorkflowCondition.AnalyzeExpression(expression).References.Any(reference =>
            WorkflowConditionPath.TryParse(reference, out var path)
            && string.Equals(path.Root, WorkflowConditionPath.FormDataRoot, StringComparison.Ordinal));

    private static bool AstReferencesFormData(WorkflowConditionAst ast)
        => ast switch
        {
            WorkflowConditionCompare compare => WorkflowConditionPath.TryParseFormData(compare.Field, out _),
            WorkflowConditionGroup group => group.Children.Any(AstReferencesFormData),
            _ => false
        };
}
