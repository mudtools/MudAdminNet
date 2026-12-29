using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 设计态模拟运行（只读 dry-run）：按输入变量推演路径、命中分支与各节点办理人。
/// 复用运行时 <see cref="WorkflowPath"/> 与 <see cref="WorkflowAssigneeService"/>，保证模拟与真实流转同源。
/// </summary>
public sealed class SimulateFlowDefinitionQueryHandler(
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    WorkflowAssigneeService assignees,
    IWorkflowSpelBeanResolver spelBeans,
    ISystemDirectory directory,
    ICurrentUser currentUser)
    : IQueryHandler<SimulateFlowDefinitionQuery, WorkflowSimulationVo>
{
    private const int MaxSteps = 200;

    public async ValueTask<WorkflowSimulationVo> Handle(SimulateFlowDefinitionQuery query,
        CancellationToken cancellationToken)
    {
        var definition = await definitions.GetAsync(query.DefinitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, cancellationToken);
        var skips = await definitions.GetSkipsAsync(definition.Id, cancellationToken);
        if (nodes.Count == 0)
        {
            throw new ServiceException(WorkflowMessages.NotDrawFlow);
        }

        var variables = WorkflowVariables.CopyMap(query.Variables);
        var initiatorId = currentUser.UserId ?? 0;
        if (initiatorId > 0)
        {
            WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, initiatorId);
            if (currentUser.DeptId is { } deptId)
            {
                variables.TryAdd(WorkflowConstants.InitiatorDeptId, deptId);
            }
        }

        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        await ValidateFormDataAsync(applyNode, variables, cancellationToken);

        var result = new WorkflowSimulationVo();

        await AddUserStepAsync(result, applyNode, "apply", initiatorId, variables, cancellationToken);

        var firstNext = skips
            .Where(skip => skip.NowNodeCode == applyNode.NodeCode
                           && skip.SkipType == WorkflowSkipType.Pass)
            .Select(skip => skip.NextNodeCode)
            .FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstNext))
        {
            result.Steps.Add(new WorkflowSimulationStepVo
            {
                NodeCode = applyNode.NodeCode,
                NodeName = applyNode.NodeName,
                Action = "branch",
                Warning = "申请节点没有审批通过跳转"
            });
            result.Success = true;
            return result;
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { applyNode.NodeCode };
        await WalkAsync(firstNext, depth: 0);

        result.Success = true;
        return result;

        async Task WalkAsync(string startCode, int depth)
        {
            if (depth > 20)
            {
                result.Steps.Add(new WorkflowSimulationStepVo
                {
                    NodeCode = startCode,
                    Action = "branch",
                    Warning = "流程嵌套层级过深，模拟已停止"
                });
                return;
            }

            var code = startCode;
            while (!string.IsNullOrWhiteSpace(code))
            {
                if (result.Steps.Count >= MaxSteps)
                {
                    result.Steps.Add(new WorkflowSimulationStepVo
                    {
                        NodeCode = code,
                        Action = "branch",
                        Warning = "模拟步骤超过上限，可能存在环路"
                    });
                    return;
                }

                var node = nodes.FirstOrDefault(item => item.NodeCode == code);
                if (node is null)
                {
                    result.Steps.Add(new WorkflowSimulationStepVo
                    {
                        NodeCode = code,
                        Action = "branch",
                        Warning = $"跳转目标节点不存在：{code}"
                    });
                    return;
                }

                if (!visited.Add(node.NodeCode))
                {
                    result.Steps.Add(new WorkflowSimulationStepVo
                    {
                        NodeCode = node.NodeCode,
                        NodeName = node.NodeName,
                        Action = "branch",
                        Warning = "检测到环路，模拟已停止"
                    });
                    return;
                }

                if (node.NodeType == WorkflowNodeType.End)
                {
                    result.Steps.Add(new WorkflowSimulationStepVo
                    {
                        NodeCode = node.NodeCode,
                        NodeName = node.NodeName,
                        NodeKind = WorkflowNodeKindConstants.Approval,
                        Action = "end"
                    });
                    return;
                }

                if (WorkflowPath.IsGateway(node.NodeType))
                {
                    await WalkGatewayAsync(node, depth);
                    return;
                }

                var kind = WorkflowNodeKindConfig.Parse(node);
                if (kind.IsDecision)
                {
                    try
                    {
                        var config = WorkflowDecisionConfig.Parse(node)
                                     ?? throw new DomainException($"规则集节点【{node.NodeName}】未配置规则");
                        var rule = config.Match(variables, spelBeans);
                        result.Steps.Add(new WorkflowSimulationStepVo
                        {
                            NodeCode = node.NodeCode,
                            NodeName = node.NodeName,
                            NodeKind = kind.Kind,
                            Action = "branch",
                            Condition = rule.IsElse ? "其他条件（else）" : rule.When!
                        });
                        WorkflowDecisionConfig.ApplyAssignments(rule, variables, spelBeans);
                        code = rule.Target;
                    }
                    catch (DomainException ex)
                    {
                        result.Steps.Add(new WorkflowSimulationStepVo
                        {
                            NodeCode = node.NodeCode,
                            NodeName = node.NodeName,
                            NodeKind = kind.Kind,
                            Action = "branch",
                            Warning = ex.Message
                        });
                        return;
                    }
                    continue;
                }

                if (kind.IsAutomation)
                {
                    result.Steps.Add(new WorkflowSimulationStepVo
                    {
                        NodeCode = node.NodeCode,
                        NodeName = node.NodeName,
                        NodeKind = kind.Kind,
                        Action = "automation",
                        Warning = NodeActionWarning(node)
                    });
                }
                else
                {
                    var action = kind.IsCc ? "cc" : "approve";
                    await AddUserStepAsync(result, node, action, initiatorId, variables, cancellationToken,
                        kind.Kind);
                }

                var next = skips
                    .Where(skip => skip.NowNodeCode == node.NodeCode
                                   && skip.SkipType == WorkflowSkipType.Pass)
                    .Select(skip => skip.NextNodeCode)
                    .FirstOrDefault();
                if (string.IsNullOrWhiteSpace(next))
                {
                    result.Steps.Add(new WorkflowSimulationStepVo
                    {
                        NodeCode = node.NodeCode,
                        NodeName = node.NodeName,
                        Action = "branch",
                        Warning = "节点没有审批通过跳转"
                    });
                    return;
                }
                code = next;
            }
        }

        async Task WalkGatewayAsync(FlowNode gateway, int depth)
        {
            var outgoing = skips.Where(skip => skip.NowNodeCode == gateway.NodeCode).ToList();
            var matched = MatchSkips(gateway, outgoing, variables);
            if (matched.Count == 0)
            {
                result.Steps.Add(new WorkflowSimulationStepVo
                {
                    NodeCode = gateway.NodeCode,
                    NodeName = gateway.NodeName,
                    Action = "branch",
                    Warning = "未匹配到任何分支条件"
                });
                return;
            }

            foreach (var skip in matched)
            {
                result.Steps.Add(new WorkflowSimulationStepVo
                {
                    NodeCode = gateway.NodeCode,
                    NodeName = gateway.NodeName,
                    Action = "branch",
                    Condition = skip.SkipCondition
                });
                await WalkAsync(skip.NextNodeCode, depth + 1);
            }
        }
    }

    /// <summary>在线表单绑定按精确版本 Schema 校验示例 formData；业务/无表单跳过</summary>
    private async Task ValidateFormDataAsync(FlowNode applyNode, Dictionary<string, object?> variables,
        CancellationToken ct)
    {
        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (!binding.IsOnline || binding.FormId is not { } formId || binding.FormVersionId is not { } versionId)
        {
            return;
        }
        var version = await forms.GetVersionAsync(versionId, ct);
        if (version is null || version.FormId != formId || string.IsNullOrWhiteSpace(version.FormContent))
        {
            throw new ServiceException("流程绑定的在线表单精确版本不存在，无法按真实 Schema 模拟");
        }
        var formData = variables.TryGetValue(WorkflowVariables.FormData, out var raw)
            ? WorkflowFormRuleValidator.ToDataDictionary(raw)
            : null;
        try
        {
            WorkflowFormRuleValidator.ValidateData(version.FormContent, formData);
        }
        catch (DomainException ex)
        {
            throw new ServiceException($"表单数据校验失败：{ex.Message}");
        }
    }

    private List<FlowSkip> MatchSkips(FlowNode gateway, List<FlowSkip> outgoing,
        IReadOnlyDictionary<string, object?> variables)
    {
        if (gateway.NodeType == WorkflowNodeType.Parallel)
        {
            return outgoing;
        }

        if (gateway.NodeType == WorkflowNodeType.Inclusive)
        {
            return outgoing
                .Where(skip => string.IsNullOrWhiteSpace(skip.SkipCondition)
                               || WorkflowCondition.Evaluate(skip.SkipCondition, variables, spelBeans))
                .ToList();
        }

        FlowSkip? fallback = null;
        foreach (var skip in outgoing)
        {
            if (string.IsNullOrWhiteSpace(skip.SkipCondition))
            {
                fallback = skip;
                continue;
            }
            if (WorkflowCondition.Evaluate(skip.SkipCondition, variables, spelBeans))
            {
                return [skip];
            }
        }
        return fallback is null ? [] : [fallback];
    }

    private async Task AddUserStepAsync(WorkflowSimulationVo result, FlowNode node, string action,
        long initiatorId, IReadOnlyDictionary<string, object?> variables, CancellationToken ct,
        string? nodeKind = null)
    {
        var kind = nodeKind ?? WorkflowNodeKindConfig.Parse(node).Kind;
        var step = new WorkflowSimulationStepVo
        {
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            NodeKind = kind,
            Action = action
        };

        try
        {
            IReadOnlyList<long> ids;
            if (string.Equals(action, "apply", StringComparison.Ordinal))
            {
                ids = initiatorId > 0 ? [initiatorId] : [];
            }
            else
            {
                ids = await assignees.ResolveAsync(node.PermissionFlag, initiatorId, variables,
                    WorkflowNodeEventConfig.AllowsSelfApproval(node), ct);
            }
            if (ids.Count > 0)
            {
                var names = await directory.GetUserNamesAsync(ids, ct);
                step.Approvers = ids
                    .Select(id => new WorkflowSimulationUserVo
                    {
                        UserId = id,
                        NickName = names.GetValueOrDefault(id)
                    })
                    .ToList();
            }
        }
        catch (DomainException ex)
        {
            step.Warning = ex.Message;
        }

        result.Steps.Add(step);
    }

    private static string? NodeActionWarning(FlowNode node)
    {
        var count = WorkflowAutomationConfig.Parse(node).Count;
        return count == 0 ? "自动化节点未配置任何动作" : null;
    }
}
